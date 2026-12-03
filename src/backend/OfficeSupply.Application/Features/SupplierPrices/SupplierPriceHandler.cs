using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.SupplierPrices;

public sealed class SupplierPriceHandler(ISupplierPriceStore store)
{
    public Task<SupplierPriceResult> CreateAsync(CreateSupplierPrice command, CancellationToken token)
    {
        var currency = command.Currency?.Trim().ToUpperInvariant() ?? QuotationDraft.DefaultCurrency;
        var reason = command.Reason?.Trim();
        if (currency != QuotationDraft.DefaultCurrency || command.SupplierId == Guid.Empty || command.ProductId == Guid.Empty ||
            command.QuotationItemId == Guid.Empty || !QuotationDraft.IsValidUnitPrice(command.UnitPrice) ||
            reason is not { Length: >= 1 and <= 1000 })
            return Task.FromResult(new SupplierPriceResult(400, Code: "VALIDATION_FAILED"));

        return store.CreateAsync(command with { Currency = currency, Reason = reason }, token);
    }

    public Task<SupplierPriceResult> ListAsync(Guid actorId, SupplierPriceQuery query, CancellationToken token)
    {
        var currency = query.Currency?.Trim().ToUpperInvariant();
        if (currency is not (null or QuotationDraft.DefaultCurrency) || query.SupplierId == Guid.Empty || query.ProductId == Guid.Empty)
            return Task.FromResult(new SupplierPriceResult(400, Code: "VALIDATION_FAILED"));
        return store.ListAsync(actorId, query with { Currency = currency }, token);
    }
}
