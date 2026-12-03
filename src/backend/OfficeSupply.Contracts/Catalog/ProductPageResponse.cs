namespace OfficeSupply.Contracts.Catalog;

public sealed record ProductPageResponse(ProductResponse[] Items, int Page, int PageSize, int TotalCount);
