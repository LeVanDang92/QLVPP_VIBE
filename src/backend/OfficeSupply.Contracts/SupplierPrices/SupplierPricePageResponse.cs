namespace OfficeSupply.Contracts.SupplierPrices;

public sealed record SupplierPricePageResponse(IReadOnlyList<SupplierPriceResponse> Items, int Page, int PageSize, int TotalCount);
