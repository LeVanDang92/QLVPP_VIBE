namespace OfficeSupply.Application.Features.Units;

public sealed record UnitOfMeasureQuery(int Page, int PageSize, string Sort, string? Search, bool? IsActive);
