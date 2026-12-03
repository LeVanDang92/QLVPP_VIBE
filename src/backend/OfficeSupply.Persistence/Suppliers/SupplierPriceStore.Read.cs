using System.Data;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Suppliers;

internal sealed partial class SupplierPriceStore
{
    public async Task<SupplierPriceResult> ListAsync(Guid actorId, SupplierPriceQuery query, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        if (!await HasAllAsync(actorId, SupplierPricePermissions.View, token)) return new(403);
        var viewQuotation = await HasAllAsync(actorId, QuotationPermissions.Manage, token);
        var rows = Filter(query.SupplierId, query.ProductId, query.Currency);
        if (await HasOverlapAsync(rows, token)) return new(409, Code: "PRICE_PERIOD_INCONSISTENT");

        if (query.AsOf is { } asOf) rows = EffectiveOn(rows, asOf);
        var count = await rows.CountAsync(token);
        var page = await Project(rows.OrderByDescending(row => row.EffectiveFrom).ThenBy(row => row.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize), viewQuotation).ToArrayAsync(token);
        await transaction.CommitAsync(token);
        return new(200, Page: new(page, query.Page, query.PageSize, count));
    }

    // A composed caller can reuse its own transaction and holds the price-key lock when confirming a purchase.
    public async Task<SupplierPriceResult> FindEffectiveAsync(Guid actorId, SupplierPriceKey key, DateOnly asOf, CancellationToken token)
    {
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token) : null;
        if (!await HasAllAsync(actorId, SupplierPricePermissions.View, token)) return new(403);
        var rows = Filter(key.SupplierId, key.ProductId, key.Currency);
        if (await HasOverlapAsync(rows, token)) return new(409, Code: "PRICE_PERIOD_INCONSISTENT");
        var viewQuotation = await HasAllAsync(actorId, QuotationPermissions.Manage, token);
        var price = await Project(EffectiveOn(rows, asOf), viewQuotation).SingleOrDefaultAsync(token);
        if (transaction is not null) await transaction.CommitAsync(token);
        return new(200, Data: price);
    }

    private IQueryable<SupplierProductPrice> Filter(Guid? supplier, Guid? product, string? currency)
    {
        var rows = db.Set<SupplierProductPrice>().AsNoTracking();
        if (supplier is { } supplierId) rows = rows.Where(row => row.SupplierId == supplierId);
        if (product is { } productId) rows = rows.Where(row => row.ProductId == productId);
        if (currency is not null) rows = rows.Where(row => row.Currency == currency);
        return rows;
    }

    private static IQueryable<SupplierProductPrice> EffectiveOn(IQueryable<SupplierProductPrice> rows, DateOnly asOf) =>
        rows.Where(row => row.EffectiveFrom <= asOf && (row.EffectiveTo == null || asOf < row.EffectiveTo));

    private static Task<bool> HasOverlapAsync(IQueryable<SupplierProductPrice> rows, CancellationToken token) =>
        rows.AnyAsync(earlier => rows.Any(later =>
            earlier.SupplierId == later.SupplierId && earlier.ProductId == later.ProductId &&
            earlier.Currency == later.Currency && earlier.EffectiveFrom < later.EffectiveFrom &&
            (earlier.EffectiveTo == null || later.EffectiveFrom < earlier.EffectiveTo)), token);

    private static IQueryable<SupplierPriceData> Project(IQueryable<SupplierProductPrice> rows, bool viewQuotation) =>
        rows.Select(row => new SupplierPriceData(row.Id, row.SupplierId, row.ProductId,
            viewQuotation ? row.QuotationItemId : null, row.Currency, row.UnitPrice, row.EffectiveFrom, row.EffectiveTo,
            row.CreatedAt, row.UpdatedAt, EF.Property<byte[]>(row, "RowVersion")));
}
