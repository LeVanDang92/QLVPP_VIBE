using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Categories;
using OfficeSupply.Application.Features.Products;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Catalog;

internal sealed class ProductStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IdempotencyStore idempotency, TimeProvider time) : IProductStore
{
    public async Task<AdministrationPage<ProductData>> ListAsync(ProductQuery request, CancellationToken token)
    {
        var rows = db.Products.AsNoTracking()
            .Where(product => request.CategoryId == null || product.CategoryId == request.CategoryId)
            .Where(product => request.UnitOfMeasureId == null || product.UnitOfMeasureId == request.UnitOfMeasureId)
            .Where(product => request.IsActive == null || product.IsActive == request.IsActive)
            .Where(product => request.Search == null || product.Code.Contains(request.Search) || product.Name.Contains(request.Search));

        var count = await rows.CountAsync(token);
        var ordered = request.Sort switch
        {
            "-code" => rows.OrderByDescending(product => product.Code),
            "name" => rows.OrderBy(product => product.Name),
            "-name" => rows.OrderByDescending(product => product.Name),
            _ => rows.OrderBy(product => product.Code)
        };
        var items = await Project(ordered.ThenBy(product => product.Id).Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)).ToArrayAsync(token);
        return new(items, request.Page, request.PageSize, count);
    }

    public Task<ProductData?> FindAsync(Guid id, CancellationToken token) =>
        Project(db.Products.AsNoTracking().Where(product => product.Id == id)).SingleOrDefaultAsync(token);

    public Task<ProductResult> CreateAsync(ProductChange change, ProductValues values, CancellationToken token) =>
        WriteAsync(change, values, "product.create", token);

    public Task<ProductResult> UpdateAsync(ProductChange change, ProductValues values, CancellationToken token) =>
        WriteAsync(change, values, "product.update", token);

    public Task<ProductResult> DeactivateAsync(ProductChange change, CancellationToken token) =>
        WriteAsync(change, null, "product.deactivate", token);

    private async Task<ProductResult> WriteAsync(ProductChange change, ProductValues? values, string operation,
        CancellationToken token)
    {
        // Keep references stable until commit while allowing distinct idempotency keys to use their own locks.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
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
        var hash = key is null ? null : IdempotencyStore.Hash(new { change.Id, change.Version, Values = Snapshot(values) });
        if (key is not null && hash is not null)
        {
            var cached = await idempotency.FindActiveAsync(change.Actor, operation, key, now, token);
            if (cached is not null)
            {
                if (!CryptographicOperations.FixedTimeEquals(cached.RequestHash, hash))
                {
                    return new(409, Code: "IDEMPOTENCY_CONFLICT");
                }

                return new(cached.StatusCode, JsonSerializer.Deserialize<ProductData>(cached.ResponseJson ??
                    throw new InvalidOperationException("The product replay is missing its response.")));
            }
        }

        Product? product = null;
        if (change.Id is { } id)
        {
            product = await db.Products.FromSql($"SELECT * FROM [catalog].[Products] WITH (UPDLOCK) WHERE [Id] = {id}")
                .SingleOrDefaultAsync(token);
            if (product is null)
            {
                return new(404);
            }

            if (!RowVersions.Matches(db, product, change.Version))
            {
                return new(412, Code: "CONCURRENCY_CONFLICT");
            }
        }

        if (values is not null)
        {
            var invalidCode = await ValidateReferencesAsync(values, product, token);
            if (invalidCode is not null)
            {
                return new(400, Code: invalidCode);
            }
        }

        var before = product is null ? null : Snapshot(product);
        var create = change.Id is null;
        var changed = true;
        if (create && values is not null)
        {
            product = new Product(values, now, change.Actor);
            db.Products.Add(product);
        }
        else if (product is null)
        {
            throw new InvalidOperationException("The product command is missing its values.");
        }
        else if (values is null)
        {
            changed = product.Deactivate(now, change.Actor);
        }
        else
        {
            product.Update(values, now, change.Actor);
            db.Entry(product).Property(row => row.UpdatedAt).IsModified = true;
        }

        if (changed)
        {
            db.AuditLogs.Add(new AuditLog
            {
                ActorId = change.Actor,
                Action = operation,
                ResourceType = "Product",
                ResourceId = product.Id,
                OccurredAt = now,
                CorrelationId = change.CorrelationId,
                BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
                AfterJson = JsonSerializer.Serialize(Snapshot(product))
            });
        }

        try
        {
            await db.SaveChangesAsync(token);
            var data = await FindAsync(product.Id, token) ?? throw new InvalidOperationException("The written product is missing.");
            var status = create ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(change.Actor, operation, key, hash, status, data, product.Id, now);
                await db.SaveChangesAsync(token);
            }

            await transaction.CommitAsync(token);
            return new(status, data);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException exception) when (exception.Entries.Any(entry => entry.Entity is Product) &&
            exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return new(409, Code: "DUPLICATE_VALUE");
        }
        catch (DbUpdateException exception) when (exception.Entries.Any(entry => entry.Entity is Product) &&
            exception.InnerException is SqlException { Number: 547 })
        {
            return new(400, Code: "INVALID_CATALOG_REFERENCE");
        }
    }

    private async Task<string?> ValidateReferencesAsync(ProductValues input, Product? product, CancellationToken token)
    {
        var category = await db.Categories.Where(row => row.Id == input.CategoryId)
            .Select(row => (bool?)row.IsActive).SingleOrDefaultAsync(token);
        if (category is null)
        {
            return "INVALID_CATEGORY";
        }

        if (!ProductReferences.IsSelectable(category.Value, input.CategoryId, product?.CategoryId))
        {
            return "INACTIVE_CATEGORY";
        }

        var unit = await db.UnitsOfMeasure.Where(row => row.Id == input.UnitOfMeasureId)
            .Select(row => (bool?)row.IsActive).SingleOrDefaultAsync(token);
        if (unit is null)
        {
            return "INVALID_UNIT_OF_MEASURE";
        }

        return ProductReferences.IsSelectable(unit.Value, input.UnitOfMeasureId, product?.UnitOfMeasureId)
            ? null : "INACTIVE_UNIT_OF_MEASURE";
    }

    private IQueryable<ProductData> Project(IQueryable<Product> products) =>
        from product in products
        join category in db.Categories.AsNoTracking() on product.CategoryId equals category.Id
        join unit in db.UnitsOfMeasure.AsNoTracking() on product.UnitOfMeasureId equals unit.Id
        select new ProductData(product.Id, product.Code, product.Name, product.CategoryId, category.Name, category.IsActive,
            product.UnitOfMeasureId, unit.Name, unit.IsActive, product.Description,
            MinimumStockQuantity.Format(product.MinimumStockLevel), product.IsActive, product.CreatedAt, product.UpdatedAt,
            Convert.ToBase64String(EF.Property<byte[]>(product, "RowVersion")));

    private static object? Snapshot(ProductValues? values) => values is null ? null : new
    {
        values.Code,
        values.Name,
        values.CategoryId,
        values.UnitOfMeasureId,
        values.Description,
        MinimumStockLevel = MinimumStockQuantity.Format(values.MinimumStockLevel)
    };

    private static object Snapshot(Product product) => new
    {
        product.Code,
        product.Name,
        product.CategoryId,
        product.UnitOfMeasureId,
        product.Description,
        MinimumStockLevel = MinimumStockQuantity.Format(product.MinimumStockLevel),
        product.IsActive
    };
}
