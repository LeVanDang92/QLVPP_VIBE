using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Warehouses;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Inventory;

internal sealed class WarehouseStore(OfficeSupplyDbContext db, WarehouseAccess access,
    IdempotencyStore idempotency, TimeProvider time) : IWarehouseStore
{
    public async Task<AdministrationPage<WarehouseData>> ListAsync(WarehouseQuery query, WarehouseScope scope, CancellationToken token)
    {
        var rows = Scoped(db.Warehouses.AsNoTracking(), scope)
            .Where(warehouse => query.DepartmentId == null || warehouse.DepartmentId == query.DepartmentId)
            .Where(warehouse => query.IsActive == null || warehouse.IsActive == query.IsActive)
            .Where(warehouse => query.Search == null || warehouse.Code.Contains(query.Search) || warehouse.Name.Contains(query.Search));
        rows = query.WarehouseKind switch
        {
            "central" => rows.Where(warehouse => warehouse.DepartmentId == null),
            "departmental" => rows.Where(warehouse => warehouse.DepartmentId != null),
            _ => rows
        };
        var count = await rows.CountAsync(token);
        var sorted = query.Sort switch
        {
            "-code" => rows.OrderByDescending(warehouse => warehouse.Code),
            "name" => rows.OrderBy(warehouse => warehouse.Name),
            "-name" => rows.OrderByDescending(warehouse => warehouse.Name),
            _ => rows.OrderBy(warehouse => warehouse.Code)
        };
        var items = await Project(sorted.ThenBy(warehouse => warehouse.Id).Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)).ToArrayAsync(token);
        return new(items, query.Page, query.PageSize, count);
    }

    public Task<WarehouseData?> FindAsync(Guid id, WarehouseScope scope, CancellationToken token) =>
        Project(Scoped(db.Warehouses.AsNoTracking(), scope).Where(warehouse => warehouse.Id == id)).SingleOrDefaultAsync(token);

    public Task<WarehouseResult> CreateAsync(WarehouseChange change, CancellationToken token) =>
        WriteAsync(change, "warehouse.create", token);

    public Task<WarehouseResult> UpdateAsync(WarehouseChange change, CancellationToken token) =>
        WriteAsync(change, "warehouse.update", token);

    public Task<WarehouseResult> DeactivateAsync(WarehouseChange change, CancellationToken token) =>
        change.Key.HasValue && db.Database.CurrentTransaction is null
            ? SqlDeadlockRetry.RunAsync(db, () => WriteAsync(change, "warehouse.deactivate", token), token)
            : WriteAsync(change, "warehouse.deactivate", token);

    private async Task<WarehouseResult> WriteAsync(WarehouseChange change, string operation, CancellationToken token)
    {
        // Hold the department and permission reads until the warehouse mutation commits.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var key = change.Key?.ToString("D");
        if (key is not null)
        {
            await idempotency.LockAsync(change.Actor, operation, key, token);
        }

        var scope = await access.ResolveAsync(change.Actor, read: false, token);
        if (!scope.Granted)
        {
            return new(403);
        }

        Warehouse? warehouse = null;
        if (change.Id is { } id)
        {
            warehouse = await Scoped(WarehouseWriteLocks.Rows(db).Where(warehouse => warehouse.Id == id), scope)
                .SingleOrDefaultAsync(token);
            if (warehouse is null)
            {
                return new(404);
            }
        }
        else if (!scope.Includes(change.DepartmentId))
        {
            return new(change.DepartmentId is null ? 403 : 404);
        }

        var now = time.GetUtcNow();
        var hash = key is null ? null : IdempotencyStore.Hash(new
        {
            change.Id,
            change.Code,
            change.Name,
            change.DepartmentId,
            change.Version
        });
        if (key is not null && hash is not null)
        {
            var cached = await idempotency.FindActiveAsync(change.Actor, operation, key, now, token);
            if (cached is not null)
            {
                if (!CryptographicOperations.FixedTimeEquals(cached.RequestHash, hash))
                {
                    return new(409, Code: "IDEMPOTENCY_CONFLICT");
                }

                var replay = JsonSerializer.Deserialize<WarehouseData>(cached.ResponseJson ??
                    throw new InvalidOperationException("The warehouse replay is missing its response."))
                    ?? throw new InvalidOperationException("The warehouse replay is invalid.");
                return scope.Includes(replay.DepartmentId) ? new(cached.StatusCode, replay) : new(404);
            }
        }

        if (warehouse is not null && !RowVersions.Matches(db, warehouse, change.Version))
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }

        var create = warehouse is null;
        var before = warehouse is null ? null : Snapshot(warehouse);
        var changed = true;
        if (warehouse is null)
        {
            if (change.DepartmentId is { } department &&
                !await db.Departments.AnyAsync(row => row.Id == department && row.IsActive, token))
            {
                return new(400, Code: "INVALID_WAREHOUSE_DEPARTMENT");
            }

            warehouse = new Warehouse(change.Code ?? "", change.Name ?? "", change.DepartmentId, now, change.Actor);
            db.Warehouses.Add(warehouse);
        }
        else if (operation == "warehouse.deactivate")
        {
            changed = warehouse.Deactivate(now, change.Actor);
        }
        else
        {
            warehouse.Update(change.Code ?? "", change.Name ?? "", now, change.Actor);
            db.Entry(warehouse).Property(row => row.UpdatedAt).IsModified = true;
        }

        if (changed)
        {
            db.AuditLogs.Add(new AuditLog
            {
                ActorId = change.Actor,
                Action = operation,
                ResourceType = "Warehouse",
                ResourceId = warehouse.Id,
                OccurredAt = now,
                CorrelationId = change.CorrelationId,
                BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
                AfterJson = JsonSerializer.Serialize(Snapshot(warehouse))
            });
        }

        try
        {
            await db.SaveChangesAsync(token);
            var detail = await FindAsync(warehouse.Id, scope, token) ??
                throw new InvalidOperationException("The written warehouse is missing.");
            var status = create ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(change.Actor, operation, key, hash, status, detail, warehouse.Id, now);
                await db.SaveChangesAsync(token);
            }

            await transaction.CommitAsync(token);
            return new(status, detail);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException exception) when (exception.Entries.Any(entry => entry.Entity is Warehouse) &&
            exception.InnerException is SqlException { Number: 2601 or 2627 } sql)
        {
            return new(409, Code: ConflictCode(sql.Message));
        }
        catch (DbUpdateException exception) when (exception.Entries.Any(entry => entry.Entity is Warehouse) &&
            exception.InnerException is SqlException { Number: 547 })
        {
            return new(400, Code: "INVALID_WAREHOUSE_DEPARTMENT");
        }
    }

    private static string ConflictCode(string message)
    {
        if (message.Contains("UX_Warehouses_ActiveCentral", StringComparison.Ordinal))
        {
            return "CENTRAL_WAREHOUSE_ALREADY_ACTIVE";
        }

        if (message.Contains("UX_Warehouses_ActiveDepartment", StringComparison.Ordinal))
        {
            return "DEPARTMENT_WAREHOUSE_ALREADY_ACTIVE";
        }

        return "DUPLICATE_VALUE";
    }

    private IQueryable<Warehouse> Scoped(IQueryable<Warehouse> warehouses, WarehouseScope scope) =>
        ApplyScope(db, warehouses, scope);

    internal static IQueryable<Warehouse> ApplyScope(OfficeSupplyDbContext db, IQueryable<Warehouse> warehouses, WarehouseScope scope) =>
        warehouses.Where(warehouse => scope.All ||
            (scope.DepartmentId != null && warehouse.DepartmentId == scope.DepartmentId) ||
            (scope.AssignedUserId != null && warehouse.IsActive && db.UserWarehouseAssignments.Any(assignment =>
                assignment.UserId == scope.AssignedUserId && assignment.WarehouseId == warehouse.Id)));

    private IQueryable<WarehouseData> Project(IQueryable<Warehouse> warehouses) =>
        from warehouse in warehouses
        join department in db.Departments.AsNoTracking() on warehouse.DepartmentId equals (Guid?)department.Id into departments
        from department in departments.DefaultIfEmpty()
        select new WarehouseData(warehouse.Id, warehouse.Code, warehouse.Name, warehouse.DepartmentId,
            department == null ? null : department.Name, warehouse.IsActive, warehouse.CreatedAt, warehouse.UpdatedAt,
            Convert.ToBase64String(EF.Property<byte[]>(warehouse, "RowVersion")));

    private static object Snapshot(Warehouse warehouse) =>
        new { warehouse.Code, warehouse.Name, warehouse.DepartmentId, warehouse.IsActive };
}
