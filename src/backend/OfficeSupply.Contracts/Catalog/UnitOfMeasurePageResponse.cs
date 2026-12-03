namespace OfficeSupply.Contracts.Catalog;

public sealed record UnitOfMeasurePageResponse(UnitOfMeasureResponse[] Items, int Page, int PageSize, int TotalCount);
