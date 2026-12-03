using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Procurement;

internal sealed class PurchaseOrderStore(OfficeSupplyDbContext db) : IPurchaseOrderStore
{
    public async Task<(PurchaseOrder Order, byte[] Version)?> LoadAsync(Guid id, CancellationToken token)
    {
        var order = await db.Set<PurchaseOrder>().Include(row => row.Items).SingleOrDefaultAsync(row => row.Id == id, token);
        if (order is null) return null;
        var version = db.Entry(order).Property<byte[]>("RowVersion").CurrentValue ??
            throw new InvalidOperationException("SQL Server did not return the purchase order version.");
        return (order, version.ToArray());
    }

    public PurchaseOrder StageDraft(string number, PurchaseOrderDraft draft, DateTimeOffset now, Guid? actor)
    {
        var order = new PurchaseOrder(number, draft, now, actor);
        db.Add(order);
        return order;
    }

    public void StageDraftItems(PurchaseOrder order, byte[] expectedVersion, IReadOnlyList<PurchaseOrderLine> lines,
        DateTimeOffset now, Guid? actor)
    {
        var entry = db.Entry(order);
        if (entry.State is not (EntityState.Unchanged or EntityState.Modified) || !entry.Collection(row => row.Items).IsLoaded)
            throw new InvalidOperationException("Load the full purchase order through the scoped store before staging changes.");
        if (!RowVersions.Matches(db, order, expectedVersion))
            throw new DbUpdateConcurrencyException("The purchase order version is stale.");

        var (changed, removed) = order.ReplaceDraftItems(lines, now, actor);
        if (!changed) return;
        db.RemoveRange(removed);
        // Child-only changes advance the parent token even with the same actor and timestamp.
        entry.Property(row => row.UpdatedAt).IsModified = true;
    }

    public async Task<PurchaseOrderReferenceError?> CheckDraftReferencesAsync(PurchaseOrderDraft draft, CancellationToken token)
    {
        if (!await db.Suppliers.AnyAsync(row => row.Id == draft.SupplierId && row.IsActive, token))
            return PurchaseOrderReferenceError.IneligibleSupplier;
        if (!await db.Warehouses.AnyAsync(row => row.Id == draft.WarehouseId && row.IsActive && row.DepartmentId == null, token))
            return PurchaseOrderReferenceError.IneligibleWarehouse;

        var currency = draft.Currency?.Trim().ToUpperInvariant() ?? PurchaseOrderMoney.Currency;
        foreach (var lines in draft.Items.Chunk(500))
        {
            var productIds = lines.Select(row => row.ProductId).Distinct().ToArray();
            var units = await (from product in db.Products
                               join unit in db.UnitsOfMeasure on product.UnitOfMeasureId equals unit.Id
                               where productIds.Contains(product.Id) && product.IsActive && unit.IsActive
                               select new { product.Id, product.UnitOfMeasureId })
                .ToDictionaryAsync(row => row.Id, row => row.UnitOfMeasureId, token);

            if (units.Count != productIds.Length) return PurchaseOrderReferenceError.IneligibleProductOrUnit;
            if (!await SourcesMatchAsync(draft.SupplierId, currency, lines, units, token))
                return PurchaseOrderReferenceError.IncompatiblePriceSource;
        }
        return null;
    }

    private async Task<bool> SourcesMatchAsync(Guid supplierId, string currency, IReadOnlyList<PurchaseOrderLine> lines,
        IReadOnlyDictionary<Guid, Guid> units, CancellationToken token)
    {
        var quotationIds = lines.Select(line => line.QuotationItemId).OfType<Guid>().Distinct().ToArray();
        var priceIds = lines.Select(line => line.PriceId).OfType<Guid>().Distinct().ToArray();
        var quotations = quotationIds.Length == 0 ? [] : await (
            from line in db.Set<QuotationItem>()
            join order in db.Set<Quotation>() on line.QuotationId equals order.Id
            where quotationIds.Contains(line.Id) && order.SupplierId == supplierId && order.Currency == currency
            select new { line.Id, line.ProductId, line.UnitOfMeasureId, line.UnitPrice })
            .ToDictionaryAsync(row => row.Id, token);
        var prices = priceIds.Length == 0 ? [] : await (
            from price in db.Set<SupplierProductPrice>()
            join line in db.Set<QuotationItem>() on price.QuotationItemId equals (Guid?)line.Id into source
            from line in source.DefaultIfEmpty()
            where priceIds.Contains(price.Id) && price.SupplierId == supplierId && price.Currency == currency
            select new { price.Id, price.ProductId, price.UnitPrice, price.QuotationItemId, SourceUnitId = (Guid?)line.UnitOfMeasureId })
            .ToDictionaryAsync(row => row.Id, token);

        foreach (var line in lines)
        {
            if (line.QuotationItemId is { } quotationItemId &&
                (!quotations.TryGetValue(quotationItemId, out var quote) || quote.ProductId != line.ProductId ||
                    quote.UnitOfMeasureId != units[line.ProductId] || quote.UnitPrice != line.UnitPrice))
                return false;
            if (line.PriceId is { } priceId &&
                (!prices.TryGetValue(priceId, out var price) || price.ProductId != line.ProductId ||
                    price.UnitPrice != line.UnitPrice || price.SourceUnitId is { } sourceUnit && sourceUnit != units[line.ProductId] ||
                    line.QuotationItemId is { } linked && price.QuotationItemId != linked))
                return false;
        }
        return true;
    }
}
