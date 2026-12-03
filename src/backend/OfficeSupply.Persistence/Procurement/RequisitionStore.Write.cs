using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.DocumentNumbering;
using OfficeSupply.Application.Features.OrderCycles;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class RequisitionStore
{
    public Task<RequisitionResult> WriteAsync(RequisitionChange change, CancellationToken token) => change.Key.HasValue
        ? SqlDeadlockRetry.RunAsync(db, () => WriteOnceAsync(change, token), token)
        : WriteOnceAsync(change, token);

    private async Task<RequisitionResult> WriteOnceAsync(RequisitionChange change, CancellationToken token)
    {
        var creating = change.Id is null;
        var operation = creating ? "requisition.create" : "requisition.update";
        var required = creating ? RequisitionPermissions.Create : RequisitionPermissions.Edit;
        // Read the immutable locator before locking the cycle, then re-read the authorized draft under lock.
        var cycleId = creating ? change.CycleId : await db.Set<Requisition>().AsNoTracking()
            .Where(row => row.Id == change.Id).Select(row => (Guid?)row.CycleId).SingleOrDefaultAsync(token);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var key = change.Key?.ToString("D");
        if (key is not null)
        {
            await idempotency.LockAsync(change.ActorId, operation, key, token);
        }

        if (!(await permissions.GetScopesAsync(change.ActorId, required, token)).Contains(PermissionScope.Own) ||
            await permissions.GetActiveDepartmentAsync(change.ActorId, token) is not { } department)
        {
            return new(403);
        }

        if (cycleId is null || creating && change.DepartmentId != department ||
            !(await permissions.GetScopesAsync(change.ActorId, OrderCyclePermissions.View, token)).Contains(PermissionScope.All))
        {
            return new(404);
        }

        var hash = key is null ? null : IdempotencyStore.Hash(new
        {
            cycleId,
            department,
            change.Notes,
            Lines = change.Lines.Select(line => new { line.ProductId, Quantity = line.Quantity.ToString("F3", CultureInfo.InvariantCulture), line.Reason })
        });
        if (key is not null && hash is not null &&
            await idempotency.FindActiveAsync(change.ActorId, operation, key, clock.GetUtcNow(), token) is { } cached)
        {
            var replay = JsonSerializer.Deserialize<RequisitionDetail>(cached.ResponseJson ?? "null") ??
                throw new InvalidOperationException("The requisition replay has no response.");
            if (replay.Header.DepartmentId != department || replay.Header.RequestedBy != change.ActorId)
            {
                return new(404);
            }

            return CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash)
                ? new(cached.StatusCode, replay) : new(409, Code: "IDEMPOTENCY_CONFLICT");
        }

        var cycle = await OrderCycleWriteLocks.ById(db, cycleId.Value).SingleOrDefaultAsync(token);
        if (cycle is null)
        {
            return new(404);
        }

        var requisition = creating ? null : await LockOwnedAsync(change.Id.GetValueOrDefault(), change.ActorId, department, token);
        if (!creating && requisition is null) return new(404);
        if (requisition is not null && !RowVersions.Matches(db, requisition, change.Version))
            return new(412, Code: "CONCURRENCY_CONFLICT");
        if (cycle.Status != OrderCycleStatus.Open || requisition is not null && requisition.Status != RequisitionStatus.Draft)
            return new(409, Code: "INVALID_STATE");

        var now = clock.GetUtcNow().ToUniversalTime();
        if (!cycle.IsSubmissionWindowOpen(now)) return new(409, Code: "DEADLINE_EXCEEDED");
        if (creating && await db.Set<Requisition>().AnyAsync(row => row.CycleId == cycle.Id && row.DepartmentId == department &&
                row.Status != RequisitionStatus.Cancelled && row.Status != RequisitionStatus.Rejected, token))
            return ActiveConflict();

        var lines = await ResolveLinesAsync(change.Lines, requisition, token);
        if (lines is null)
            return new(400, Code: "VALIDATION_FAILED", Detail: "Only unchanged lines may retain inactive products or former base units. Remove those lines before selecting a current product and unit.");

        var before = requisition is null ? null : Snapshot(requisition);
        if (requisition is null)
        {
            var number = await numbers.GenerateAsync(DocumentType.Requisition, DocumentNumber.PeriodFromOrderCycleCode(cycle.Code), change.ActorId, token);
            requisition = new Requisition(number, cycle.Id, department, change.ActorId, change.Notes, lines, now);
            db.Add(requisition);
        }
        else
        {
            db.RemoveRange(requisition.ReplaceDraft(change.Notes, lines, now, change.ActorId));
            // The parent concurrency token represents both the header and the complete line collection.
            db.Entry(requisition).Property(row => row.UpdatedAt).IsModified = true;
        }

        db.AuditLogs.Add(new AuditLog
        {
            ActorId = change.ActorId,
            Action = operation,
            ResourceType = nameof(Requisition),
            ResourceId = requisition.Id,
            OccurredAt = now,
            CorrelationId = change.CorrelationId,
            BeforeJson = before,
            AfterJson = Snapshot(requisition)
        });

        try
        {
            await db.SaveChangesAsync(token);
            var response = await DetailAsync(db.Set<Requisition>().AsNoTracking().Where(row => row.Id == requisition.Id), requisition.Id, token)
                ?? throw new InvalidOperationException("The written requisition is missing.");
            var status = creating ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(change.ActorId, operation, key, hash, status, response, requisition.Id, now);
                await db.SaveChangesAsync(token);
            }

            await transaction.CommitAsync(token);
            return new(status, response);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 } sql &&
            sql.Message.Contains("UX_Requisitions_ActiveCycleDepartment", StringComparison.Ordinal))
        {
            return ActiveConflict();
        }
    }

    private Task<Requisition?> LockOwnedAsync(Guid id, Guid owner, Guid department, CancellationToken token) =>
        RequisitionWriteLocks.ById(db, id).Where(row => row.DepartmentId == department && row.RequestedBy == owner)
            .Include(row => row.Items).SingleOrDefaultAsync(token);

    private async Task<RequisitionLine[]?> ResolveLinesAsync(IReadOnlyList<RequisitionLine> desired, Requisition? requisition, CancellationToken token)
    {
        var ids = desired.Select(line => line.ProductId).ToArray();
        var products = await (from product in db.Products.AsNoTracking()
                              join unit in db.UnitsOfMeasure.AsNoTracking() on product.UnitOfMeasureId equals unit.Id
                              where ids.Contains(product.Id)
                              select new { product.Id, product.UnitOfMeasureId, Active = product.IsActive && unit.IsActive })
            .ToDictionaryAsync(product => product.Id, token);
        var existing = requisition?.Items.ToDictionary(item => item.ProductId) ?? [];
        var resolved = new List<RequisitionLine>(desired.Count);
        foreach (var line in desired)
        {
            if (!products.TryGetValue(line.ProductId, out var product)) return null;
            if (existing.TryGetValue(line.ProductId, out var old))
            {
                if ((!product.Active || old.UnitOfMeasureId != product.UnitOfMeasureId) &&
                    (old.Quantity != line.Quantity || old.Reason != line.Reason)) return null;
                resolved.Add(line with { UnitOfMeasureId = old.UnitOfMeasureId });
            }
            else
            {
                if (!product.Active) return null;
                resolved.Add(line with { UnitOfMeasureId = product.UnitOfMeasureId });
            }
        }

        return resolved.ToArray();
    }

    private static RequisitionResult ActiveConflict() => new(409, Code: "ACTIVE_REQUISITION_EXISTS",
        Detail: "This department already has an active requisition for the selected cycle.");

    private static string Snapshot(Requisition row) => JsonSerializer.Serialize(new
    {
        row.Number,
        row.CycleId,
        row.DepartmentId,
        row.Notes,
        Items = row.Items.OrderBy(item => item.ProductId).Select(item => new { item.Id, item.ProductId, item.UnitOfMeasureId, item.Quantity, item.Reason })
    });
}
