namespace OfficeSupply.Application.Features.Categories;

public sealed record CategoryQuery(int Page, int PageSize, string Sort, string? Search, bool? IsActive);
