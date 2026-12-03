using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.OrderCycles;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Procurement;

internal sealed class OrderCycleStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IdempotencyStore idempotency, IOutboxWriter outbox, TimeProvider clock) : IOrderCycleStore
{
    public async Task<AdministrationPage<OrderCycleData>> ListAsync(OrderCycleQuery query, CancellationToken token)
    {
        var rows = db.OrderCycles.AsNoTracking()
            .Where(cycle => query.Status == null || cycle.Status == query.Status)
            .Where(cycle => query.Search == null || cycle.Code.Contains(query.Search));
        var count = await rows.CountAsync(token);
        var sorted = query.Sort switch
        {
            "code" => rows.OrderBy(cycle => cycle.Code),
            "deadlineAt" => rows.OrderBy(cycle => cycle.DeadlineAt),
            "-deadlineAt" => rows.OrderByDescending(cycle => cycle.DeadlineAt),
            _ => rows.OrderByDescending(cycle => cycle.Code)
        };
        var items = await Project(sorted.ThenBy(cycle => cycle.Id).Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)).ToArrayAsync(token);
        return new(items, query.Page, query.PageSize, count);
    }

    public Task<OrderCycleData?> FindAsync(Guid id, CancellationToken token) =>
        Project(db.OrderCycles.AsNoTracking().Where(cycle => cycle.Id == id)).SingleOrDefaultAsync(token);

    public Task<OrderCycleResult> WriteAsync(OrderCycleChange change, CancellationToken token)
    {
        var occurrenceId = Guid.CreateVersion7();
        return change.Key.HasValue
            ? SqlDeadlockRetry.RunAsync(db, () => WriteOnceAsync(change, occurrenceId, token), token)
            : WriteOnceAsync(change, occurrenceId, token);
    }

    private async Task<OrderCycleResult> WriteOnceAsync(OrderCycleChange change, Guid occurrenceId, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var operation = change.Action switch
        {
            OrderCycleAction.Create => "order-cycle.create",
            OrderCycleAction.Update => "order-cycle.update",
            OrderCycleAction.Open => "order-cycle.open",
            OrderCycleAction.Close => "order-cycle.close",
            OrderCycleAction.Reopen => "order-cycle.reopen",
            _ => "order-cycle.extend-deadline"
        };
        var key = change.Key?.ToString("D");
        if (key is not null)
        {
            await idempotency.LockAsync(change.ActorId, operation, key, token);
        }

        if (!(await permissions.GetScopesAsync(change.ActorId, OrderCyclePermissions.Manage, token)).Contains(PermissionScope.All))
        {
            return new(403);
        }

        var hash = key is null ? null : IdempotencyStore.Hash(new { change.Id, change.Version, change.Code, change.DeadlineAt, change.Reason });
        if (key is not null && hash is not null &&
            await idempotency.FindActiveAsync(change.ActorId, operation, key, clock.GetUtcNow(), token) is { } cached)
        {
            if (!CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash))
            {
                return new(409, Code: "IDEMPOTENCY_CONFLICT");
            }

            return new(cached.StatusCode, JsonSerializer.Deserialize<OrderCycleData>(cached.ResponseJson ?? "null") ??
                throw new InvalidOperationException("The cycle replay has no response."));
        }

        var cycle = change.Id is { } id ? await OrderCycleWriteLocks.ById(db, id).SingleOrDefaultAsync(token) : null;
        if (change.Id.HasValue && cycle is null)
        {
            return new(404);
        }
        if (cycle is not null && !RowVersions.Matches(db, cycle, change.Version))
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }

        var now = clock.GetUtcNow().ToUniversalTime();
        var previous = cycle is null ? null : Snapshot(cycle);
        if (cycle is null)
        {
            cycle = new OrderCycle(change.Code ?? "", change.DeadlineAt.GetValueOrDefault(), now, change.ActorId);
            db.OrderCycles.Add(cycle);
        }
        else
        {
            if (Apply(cycle, change, now) is { } error)
            {
                return error;
            }

            // Every successful edit advances the version, even when field values match.
            db.Entry(cycle).Property(row => row.UpdatedAt).IsModified = true;
        }

        var current = Snapshot(cycle);
        db.AuditLogs.Add(new AuditLog
        {
            Id = occurrenceId,
            ActorId = change.ActorId,
            Action = operation,
            ResourceType = nameof(OrderCycle),
            ResourceId = cycle.Id,
            OccurredAt = now,
            CorrelationId = change.CorrelationId,
            Reason = change.Reason,
            BeforeJson = previous is null ? null : JsonSerializer.Serialize(previous),
            AfterJson = JsonSerializer.Serialize(current)
        });
        await StageEventsAsync(change.Action, cycle, previous, occurrenceId, now, change.ActorId, token);

        try
        {
            await db.SaveChangesAsync(token);
            var response = new OrderCycleData(cycle.Id, cycle.Code, cycle.DeadlineAt, cycle.Status, cycle.ReopenedReason,
                cycle.CreatedAt, cycle.UpdatedAt, RowVersions.Encode(db, cycle));
            var status = change.Action == OrderCycleAction.Create ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(change.ActorId, operation, key, hash, status, response, cycle.Id, now);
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
            sql.Message.Contains("UX_OrderCycles_Code", StringComparison.Ordinal))
        {
            return new(409, Code: "DUPLICATE_VALUE");
        }
    }

    private static OrderCycleResult? Apply(OrderCycle cycle, OrderCycleChange change, DateTimeOffset now)
    {
        try
        {
            switch (change.Action)
            {
                case OrderCycleAction.Update: cycle.UpdateDraft(change.Code ?? "", change.DeadlineAt.GetValueOrDefault(), now, change.ActorId); break;
                case OrderCycleAction.Open: cycle.Open(now, change.ActorId); break;
                case OrderCycleAction.Close: cycle.Close(now, change.ActorId); break;
                case OrderCycleAction.Reopen: cycle.Reopen(change.DeadlineAt.GetValueOrDefault(), change.Reason ?? "", now, change.ActorId); break;
                case OrderCycleAction.ExtendDeadline: cycle.ExtendDeadline(change.DeadlineAt.GetValueOrDefault(), change.Reason ?? "", now, change.ActorId); break;
                default: throw new InvalidOperationException("Unsupported cycle action.");
            }
            return null;
        }
        catch (InvalidOperationException) { return new(409, Code: "INVALID_STATE"); }
        catch (ArgumentOutOfRangeException) { return new(409, Code: "DEADLINE_EXCEEDED"); }
        catch (ArgumentException error) when (error.ParamName == "deadlineAt") { return new(409, Code: "DEADLINE_NOT_EXTENDED"); }
    }

    private async Task StageEventsAsync(OrderCycleAction action, OrderCycle cycle, CycleSnapshot? previous,
        Guid occurrence, DateTimeOffset now, Guid actor, CancellationToken token)
    {
        var type = action switch
        {
            OrderCycleAction.Open => "order-cycle.opened",
            OrderCycleAction.Reopen => "order-cycle.reopened",
            OrderCycleAction.ExtendDeadline => "order-cycle.deadline-extended",
            _ => null
        };
        if (type is null || previous is null)
        {
            return;
        }

        var grants = from link in db.UserRoles
                     join grant in db.RolePermissions on link.RoleId equals grant.RoleId
                     join permission in db.Permissions on grant.PermissionId equals permission.Id
                     select new { link.UserId, grant.Scope, permission.Key };
        var recipients = await (from user in db.Users
                                join employee in db.Employees on user.EmployeeId equals (Guid?)employee.Id
                                join department in db.Departments on employee.DepartmentId equals department.Id
                                where user.IsActive && !user.MustChangePassword && employee.IsActive && department.IsActive &&
                                    grants.Any(grant => grant.UserId == user.Id && grant.Key == "requisitions.submit" && grant.Scope == PermissionScope.Own) &&
                                    grants.Any(grant => grant.UserId == user.Id && grant.Key == OrderCyclePermissions.View && grant.Scope == PermissionScope.All)
                                orderby user.Id
                                select user.Id).ToArrayAsync(token);
        var data = new CycleEventData(cycle.Code, previous.Status, cycle.Status.ToString(), previous.DeadlineAt, cycle.DeadlineAt);
        foreach (var recipient in recipients)
        {
            outbox.Stage(new(type, 1, cycle.Id, occurrence, recipient, now, actor), data, token);
        }
    }

    private static CycleSnapshot Snapshot(OrderCycle cycle) => new(cycle.Code, cycle.Status.ToString(), cycle.DeadlineAt, cycle.ReopenedReason);

    private sealed record CycleSnapshot(string Code, string Status, DateTimeOffset DeadlineAt, string? ReopenedReason);
    private sealed record CycleEventData(string Code, string PreviousStatus, string Status,
        DateTimeOffset PreviousDeadlineAt, DateTimeOffset DeadlineAt);

    private static IQueryable<OrderCycleData> Project(IQueryable<OrderCycle> rows) => rows.Select(cycle =>
        new OrderCycleData(cycle.Id, cycle.Code, cycle.DeadlineAt, cycle.Status, cycle.ReopenedReason,
            cycle.CreatedAt, cycle.UpdatedAt, Convert.ToBase64String(EF.Property<byte[]>(cycle, "RowVersion"))));
}
