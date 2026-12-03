namespace OfficeSupply.Application.Features.SupplierPrices;

public sealed record SupplierPriceData(Guid Id, Guid SupplierId, Guid ProductId, Guid? QuotationItemId,
    string Currency, decimal? UnitPrice, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, byte[] Version);
