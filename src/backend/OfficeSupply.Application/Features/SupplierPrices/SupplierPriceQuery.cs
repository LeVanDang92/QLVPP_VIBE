namespace OfficeSupply.Application.Features.SupplierPrices;

public sealed record SupplierPriceQuery(Guid? SupplierId, Guid? ProductId, string? Currency,
    DateOnly? AsOf, int Page, int PageSize);
