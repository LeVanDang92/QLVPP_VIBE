using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Suppliers;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Suppliers;

internal sealed class SupplierStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IdempotencyStore idempotency, TimeProvider time) : ISupplierStore
{
    public async Task<AdministrationPage<SupplierData>> ListAsync(SupplierQuery request, CancellationToken token)
    {
        var rows = db.Suppliers.AsNoTracking()
            .Where(supplier => request.IsActive == null || supplier.IsActive == request.IsActive)
            .Where(supplier => request.Search == null || supplier.Code.Contains(request.Search) ||
                supplier.Name.Contains(request.Search));
        var count = await rows.CountAsync(token);
        var ordered = request.Sort switch
        {
            "-code" => rows.OrderByDescending(supplier => supplier.Code),
            "name" => rows.OrderBy(supplier => supplier.Name),
            "-name" => rows.OrderByDescending(supplier => supplier.Name),
            _ => rows.OrderBy(supplier => supplier.Code)
        };
        var items = await Project(ordered.ThenBy(supplier => supplier.Id).Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)).ToArrayAsync(token);
        return new(items, request.Page, request.PageSize, count);
    }

    public Task<SupplierData?> FindAsync(Guid id, CancellationToken token) =>
        Project(db.Suppliers.AsNoTracking().Where(supplier => supplier.Id == id)).SingleOrDefaultAsync(token);

    public Task<SupplierResult> CreateAsync(SupplierChange change, CancellationToken token) =>
        WriteAsync(change, "supplier.create", token);

    public Task<SupplierResult> UpdateAsync(SupplierChange change, CancellationToken token) =>
        WriteAsync(change, "supplier.update", token);

    public Task<SupplierResult> DeactivateAsync(SupplierChange change, CancellationToken token) =>
        WriteAsync(change, "supplier.deactivate", token);

    private async Task<SupplierResult> WriteAsync(SupplierChange change, string operation, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        var key = change.Key?.ToString("D");
        if (key is not null)
        {
            await idempotency.LockAsync(change.Actor, operation, key, token);
        }

        var scopes = await permissions.GetScopesAsync(change.Actor, SupplierPermissions.Manage, token);
        if (!scopes.Contains(PermissionScope.All))
        {
            return new(403);
        }

        var now = time.GetUtcNow();
        var hash = key is null ? null : IdempotencyStore.Hash(new { change.Id, change.Values, change.Version });
        if (key is not null && hash is not null)
        {
            var cached = await idempotency.FindActiveAsync(change.Actor, operation, key, now, token);
            if (cached is not null)
            {
                if (!CryptographicOperations.FixedTimeEquals(cached.RequestHash, hash))
                {
                    return new(409, Code: "IDEMPOTENCY_CONFLICT");
                }

                return new(cached.StatusCode, JsonSerializer.Deserialize<SupplierData>(cached.ResponseJson ??
                    throw new InvalidOperationException("The supplier replay is missing its response.")));
            }
        }

        try
        {
            var create = operation == "supplier.create";
            Supplier supplier;
            object? before = null;
            var changed = true;
            if (create)
            {
                supplier = new Supplier(change.Values ?? throw new InvalidOperationException("Supplier values are required."),
                    now, change.Actor);
                db.Suppliers.Add(supplier);
            }
            else
            {
                var existing = await db.Suppliers
                    .FromSql($"SELECT * FROM [supplier].[Suppliers] WITH (UPDLOCK) WHERE [Id] = {change.Id}")
                    .SingleOrDefaultAsync(token);
                if (existing is null)
                {
                    return new(404);
                }

                supplier = existing;
                if (!RowVersions.Matches(db, supplier, change.Version))
                {
                    return new(412, Code: "CONCURRENCY_CONFLICT");
                }

                before = Snapshot(supplier);
                if (operation == "supplier.deactivate")
                {
                    changed = supplier.Deactivate(now, change.Actor);
                }
                else
                {
                    supplier.Update(change.Values ?? throw new InvalidOperationException("Supplier values are required."),
                        now, change.Actor);
                    db.Entry(supplier).Property(row => row.UpdatedAt).IsModified = true;
                }
            }

            if (changed)
            {
                db.AuditLogs.Add(new AuditLog
                {
                    ActorId = change.Actor,
                    Action = operation,
                    ResourceType = "Supplier",
                    ResourceId = supplier.Id,
                    OccurredAt = now,
                    CorrelationId = change.CorrelationId,
                    BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
                    AfterJson = JsonSerializer.Serialize(Snapshot(supplier))
                });
            }

            await db.SaveChangesAsync(token);
            var data = new SupplierData(supplier.Id, supplier.Code, supplier.Name, supplier.Email, supplier.Phone,
                supplier.Address, supplier.IsActive,
                supplier.CreatedAt, supplier.UpdatedAt, RowVersions.Encode(db, supplier));
            var status = create ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(change.Actor, operation, key, hash, status, data, supplier.Id, now);
                await db.SaveChangesAsync(token);
            }

            await transaction.CommitAsync(token);
            return new(status, data);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException exception) when (exception.Entries.Any(entry => entry.Entity is Supplier) &&
            exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return new(409, Code: "DUPLICATE_VALUE");
        }
    }

    private static IQueryable<SupplierData> Project(IQueryable<Supplier> query) =>
        query.Select(supplier => new SupplierData(supplier.Id, supplier.Code, supplier.Name, supplier.Email,
            supplier.Phone, supplier.Address, supplier.IsActive, supplier.CreatedAt, supplier.UpdatedAt,
            Convert.ToBase64String(EF.Property<byte[]>(supplier, "RowVersion"))));

    private static object Snapshot(Supplier supplier) =>
        new { supplier.Code, supplier.Name, supplier.Email, supplier.Phone, supplier.Address, supplier.IsActive };
}
