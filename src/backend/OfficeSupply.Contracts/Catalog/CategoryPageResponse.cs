namespace OfficeSupply.Contracts.Catalog;

public sealed record CategoryPageResponse(CategoryResponse[] Items, int Page, int PageSize, int TotalCount);
