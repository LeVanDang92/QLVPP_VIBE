using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class PurchaseOrderDraftStore
{
    private async Task<(PurchaseOrderLine[]? Lines, string? Error)> ResolvePricesAsync(Guid actor, PurchaseOrderDraftInput draft,
        PurchaseOrder? order, DateOnly date, CancellationToken token)
    {
        var productIds = draft.Items.Select(item => item.ProductId).ToArray();
        var previous = order?.Items.ToDictionary(item => item.ProductId) ?? [];
        var purchased = (await db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT i.ProductId AS [Value]
            FROM [procurement].[PurchaseOrderItems] i
            JOIN [procurement].[PurchaseOrders] o ON o.Id=i.PurchaseOrderId
            JOIN [supplier].[QuotationItems] q ON q.Id=i.QuotationItemId
            JOIN [supplier].[Quotations] h ON h.Id=q.QuotationId
            WHERE o.SupplierId={draft.SupplierId} AND o.Currency=CONVERT(char(3),{draft.Currency})
                AND o.OrderedAt IS NOT NULL AND o.Status<>N'Draft'
                AND h.Status=N'Accepted' AND h.SupplierId=o.SupplierId AND h.Currency=o.Currency
                AND q.ProductId=i.ProductId AND q.UnitPrice=i.UnitPrice
                AND h.ValidUntil>=CONVERT(date,SWITCHOFFSET(o.OrderedAt,'+07:00'))
            """).Where(id => productIds.Contains(id)).ToArrayAsync(token)).ToHashSet();

        var result = new List<PurchaseOrderLine>(draft.Items.Count);
        foreach (var item in draft.Items)
        {
            if (!purchased.Contains(item.ProductId) && item.QuotationItemId is null)
                return (null, "QUOTATION_REQUIRED");

            decimal amount;
            Guid? priceId = null;
            if (item.QuotationItemId is { } quoteId)
            {
                var source = await (
                    from row in db.Set<QuotationItem>()
                    join quote in db.Set<Quotation>() on row.QuotationId equals quote.Id
                    where row.Id == quoteId && row.ProductId == item.ProductId && quote.SupplierId == draft.SupplierId &&
                        quote.Status == QuotationStatus.Accepted && quote.Currency == draft.Currency && quote.ValidUntil >= date
                    select (decimal?)row.UnitPrice).SingleOrDefaultAsync(token);
                if (source is null) return (null, "PO_SOURCE_INELIGIBLE");
                amount = source.Value;
            }
            else amount = 0;

            if (item.QuotationItemId is null || item.PriceId.HasValue)
            {
                var effective = await prices.FindEffectiveAsync(actor, new(draft.SupplierId, item.ProductId,
                    draft.Currency ?? PurchaseOrderMoney.Currency), date, token);
                if (effective.Status != 200) return (null, effective.Code ?? "PO_SOURCE_INELIGIBLE");
                if (effective.Data is not { UnitPrice: { } value } price)
                    return (null, item.PriceId.HasValue ? "PO_PRICE_PREVIEW_CHANGED" : "PO_EFFECTIVE_PRICE_REQUIRED");
                if (item.PriceId is { } expected && expected != price.Id) return (null, "PO_PRICE_PREVIEW_CHANGED");
                if (item.QuotationItemId is { } quoteIdForPrice && (price.QuotationItemId != quoteIdForPrice || amount != value))
                    return (null, "PO_SOURCE_INELIGIBLE");
                priceId = price.Id;
                amount = value;

                if (item.PriceId is null && previous.TryGetValue(item.ProductId, out var old) &&
                    (old.PriceId != price.Id || old.UnitPrice != value))
                    return (null, "PO_PRICE_PREVIEW_CHANGED");
            }
            result.Add(new(item.ProductId, item.Quantity, amount, item.QuotationItemId, priceId));
        }
        return (result.ToArray(), null);
    }
}
