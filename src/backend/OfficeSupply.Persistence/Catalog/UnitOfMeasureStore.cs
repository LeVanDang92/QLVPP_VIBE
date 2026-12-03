using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Categories;
using OfficeSupply.Application.Features.Units;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Catalog;

internal sealed class UnitOfMeasureStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IdempotencyStore idempotency, TimeProvider time) : IUnitOfMeasureStore
{
    public async Task<AdministrationPage<UnitOfMeasureData>> ListAsync(UnitOfMeasureQuery request, CancellationToken token)
    {
        var rows = db.UnitsOfMeasure.AsNoTracking()
            .Where(unit => request.IsActive == null || unit.IsActive == request.IsActive)
            .Where(unit => request.Search == null || unit.Code.Contains(request.Search) ||
                unit.Name.Contains(request.Search));
        var count = await rows.CountAsync(token);
        var ordered = request.Sort switch
        {
            "-code" => rows.OrderByDescending(unit => unit.Code),
            "name" => rows.OrderBy(unit => unit.Name),
            "-name" => rows.OrderByDescending(unit => unit.Name),
            _ => rows.OrderBy(unit => unit.Code)
        };
        var items = await Project(ordered.ThenBy(unit => unit.Id).Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)).ToArrayAsync(token);
        return new(items, request.Page, request.PageSize, count);
    }

    public Task<UnitOfMeasureData?> FindAsync(Guid id, CancellationToken token) =>
        Project(db.UnitsOfMeasure.AsNoTracking().Where(unit => unit.Id == id)).SingleOrDefaultAsync(token);

    public Task<UnitOfMeasureResult> CreateAsync(UnitOfMeasureChange change, CancellationToken token) =>
        WriteAsync(change, "unit.create", token);

    public Task<UnitOfMeasureResult> UpdateAsync(UnitOfMeasureChange change, CancellationToken token) =>
        WriteAsync(change, "unit.update", token);

    public Task<UnitOfMeasureResult> DeactivateAsync(UnitOfMeasureChange change, CancellationToken token) =>
        WriteAsync(change, "unit.deactivate", token);

    private async Task<UnitOfMeasureResult> WriteAsync(UnitOfMeasureChange change, string operation, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        var key = change.Key?.ToString("D");
        if (key is not null)
        {
            await idempotency.LockAsync(change.Actor, operation, key, token);
        }

        var scopes = await permissions.GetScopesAsync(change.Actor, CategoryPermissions.Manage, token);
        if (!scopes.Contains(PermissionScope.All))
        {
            return new(403);
        }

        var now = time.GetUtcNow();
        var hash = key is null ? null : IdempotencyStore.Hash(new { change.Id, change.Code, change.Name, change.Version });
        if (key is not null && hash is not null)
        {
            var cached = await idempotency.FindActiveAsync(change.Actor, operation, key, now, token);
            if (cached is not null)
            {
                if (!CryptographicOperations.FixedTimeEquals(cached.RequestHash, hash))
                {
                    return new(409, Code: "IDEMPOTENCY_CONFLICT");
                }

                return new(cached.StatusCode, JsonSerializer.Deserialize<UnitOfMeasureData>(cached.ResponseJson ??
                    throw new InvalidOperationException("The unit replay is missing its response.")));
            }
        }

        try
        {
            var create = operation == "unit.create";
            UnitOfMeasure unit;
            object? before = null;
            var changed = true;
            if (create)
            {
                unit = new UnitOfMeasure(change.Code ?? "", change.Name ?? "", now, change.Actor);
                db.UnitsOfMeasure.Add(unit);
            }
            else
            {
                var existing = await db.UnitsOfMeasure.SingleOrDefaultAsync(row => row.Id == change.Id, token);
                if (existing is null)
                {
                    return new(404);
                }

                unit = existing;
                if (!RowVersions.Matches(db, unit, change.Version))
                {
                    return new(412, Code: "CONCURRENCY_CONFLICT");
                }

                before = Snapshot(unit);
                if (operation == "unit.deactivate")
                {
                    changed = unit.Deactivate(now, change.Actor);
                }
                else
                {
                    unit.Update(change.Code ?? "", change.Name ?? "", now, change.Actor);
                    db.Entry(unit).Property(row => row.UpdatedAt).IsModified = true;
                }
            }

            if (changed)
            {
                db.AuditLogs.Add(new AuditLog
                {
                    ActorId = change.Actor,
                    Action = operation,
                    ResourceType = "UnitOfMeasure",
                    ResourceId = unit.Id,
                    OccurredAt = now,
                    CorrelationId = change.CorrelationId,
                    BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
                    AfterJson = JsonSerializer.Serialize(Snapshot(unit))
                });
            }

            await db.SaveChangesAsync(token);
            var data = new UnitOfMeasureData(unit.Id, unit.Code, unit.Name, unit.IsActive,
                unit.CreatedAt, unit.UpdatedAt, RowVersions.Encode(db, unit));
            var status = create ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(change.Actor, operation, key, hash, status, data, unit.Id, now);
                await db.SaveChangesAsync(token);
            }

            await transaction.CommitAsync(token);
            return new(status, data);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException exception) when (exception.Entries.Any(entry => entry.Entity is UnitOfMeasure) &&
            exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return new(409, Code: "DUPLICATE_VALUE");
        }
    }

    private static IQueryable<UnitOfMeasureData> Project(IQueryable<UnitOfMeasure> query) =>
        query.Select(unit => new UnitOfMeasureData(unit.Id, unit.Code, unit.Name, unit.IsActive,
            unit.CreatedAt, unit.UpdatedAt, Convert.ToBase64String(EF.Property<byte[]>(unit, "RowVersion"))));

    private static object Snapshot(UnitOfMeasure unit) => new { unit.Code, unit.Name, unit.IsActive };
}
