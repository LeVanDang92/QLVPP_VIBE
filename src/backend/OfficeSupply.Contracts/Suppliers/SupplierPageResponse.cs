namespace OfficeSupply.Contracts.Suppliers;

public sealed record SupplierPageResponse(SupplierResponse[] Items, int Page, int PageSize, int TotalCount);
