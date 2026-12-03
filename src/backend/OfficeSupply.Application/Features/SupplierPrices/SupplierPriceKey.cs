namespace OfficeSupply.Application.Features.SupplierPrices;

public sealed record SupplierPriceKey(Guid SupplierId, Guid ProductId, string Currency);
