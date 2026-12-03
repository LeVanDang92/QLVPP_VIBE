using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Categories;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Catalog;

internal sealed class CategoryStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IdempotencyStore idempotency, TimeProvider time) : ICategoryStore
{
    public async Task<AdministrationPage<CategoryData>> ListAsync(CategoryQuery request, CancellationToken token)
    {
        var rows = db.Categories.AsNoTracking()
            .Where(category => request.IsActive == null || category.IsActive == request.IsActive)
            .Where(category => request.Search == null || category.Code.Contains(request.Search) ||
                category.Name.Contains(request.Search));
        var count = await rows.CountAsync(token);
        var ordered = request.Sort switch
        {
            "-code" => rows.OrderByDescending(category => category.Code),
            "name" => rows.OrderBy(category => category.Name),
            "-name" => rows.OrderByDescending(category => category.Name),
            _ => rows.OrderBy(category => category.Code)
        };
        var items = await Project(ordered.ThenBy(category => category.Id).Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)).ToArrayAsync(token);
        return new(items, request.Page, request.PageSize, count);
    }

    public Task<CategoryData?> FindAsync(Guid id, CancellationToken token) =>
        Project(db.Categories.AsNoTracking().Where(category => category.Id == id)).SingleOrDefaultAsync(token);

    public Task<CategoryResult> CreateAsync(CategoryChange change, CancellationToken token) =>
        WriteAsync(change, "category.create", token);

    public Task<CategoryResult> UpdateAsync(CategoryChange change, CancellationToken token) =>
        WriteAsync(change, "category.update", token);

    public Task<CategoryResult> DeactivateAsync(CategoryChange change, CancellationToken token) =>
        WriteAsync(change, "category.deactivate", token);

    private async Task<CategoryResult> WriteAsync(CategoryChange change, string operation, CancellationToken token)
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

                return new(cached.StatusCode, JsonSerializer.Deserialize<CategoryData>(cached.ResponseJson ??
                    throw new InvalidOperationException("The category replay is missing its response.")));
            }
        }

        try
        {
            var create = operation == "category.create";
            Category category;
            object? before = null;
            var changed = true;
            if (create)
            {
                category = new Category(change.Code ?? "", change.Name ?? "", now, change.Actor);
                db.Categories.Add(category);
            }
            else
            {
                var existing = await db.Categories.SingleOrDefaultAsync(row => row.Id == change.Id, token);
                if (existing is null)
                {
                    return new(404);
                }

                category = existing;
                if (!RowVersions.Matches(db, category, change.Version))
                {
                    return new(412, Code: "CONCURRENCY_CONFLICT");
                }

                before = Snapshot(category);
                if (operation == "category.deactivate")
                {
                    changed = category.Deactivate(now, change.Actor);
                }
                else
                {
                    category.Update(change.Code ?? "", change.Name ?? "", now, change.Actor);
                    db.Entry(category).Property(row => row.UpdatedAt).IsModified = true;
                }
            }

            if (changed)
            {
                db.AuditLogs.Add(new AuditLog
                {
                    ActorId = change.Actor,
                    Action = operation,
                    ResourceType = "Category",
                    ResourceId = category.Id,
                    OccurredAt = now,
                    CorrelationId = change.CorrelationId,
                    BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
                    AfterJson = JsonSerializer.Serialize(Snapshot(category))
                });
            }

            await db.SaveChangesAsync(token);
            var data = new CategoryData(category.Id, category.Code, category.Name, category.IsActive,
                category.CreatedAt, category.UpdatedAt, RowVersions.Encode(db, category));
            var status = create ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(change.Actor, operation, key, hash, status, data, category.Id, now);
                await db.SaveChangesAsync(token);
            }

            await transaction.CommitAsync(token);
            return new(status, data);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException exception) when (exception.Entries.Any(entry => entry.Entity is Category) &&
            exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return new(409, Code: "DUPLICATE_VALUE");
        }
    }

    private static IQueryable<CategoryData> Project(IQueryable<Category> query) =>
        query.Select(category => new CategoryData(category.Id, category.Code, category.Name, category.IsActive,
            category.CreatedAt, category.UpdatedAt, Convert.ToBase64String(EF.Property<byte[]>(category, "RowVersion"))));

    private static object Snapshot(Category category) => new { category.Code, category.Name, category.IsActive };
}
