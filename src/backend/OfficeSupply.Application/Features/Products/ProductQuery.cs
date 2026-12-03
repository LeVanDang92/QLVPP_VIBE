namespace OfficeSupply.Application.Features.Products;

public sealed record ProductQuery(int Page, int PageSize, string Sort, string? Search, bool? IsActive, Guid? CategoryId,
    Guid? UnitOfMeasureId);
