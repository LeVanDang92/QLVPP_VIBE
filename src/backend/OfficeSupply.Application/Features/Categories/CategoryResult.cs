namespace OfficeSupply.Application.Features.Categories;

public sealed record CategoryResult(int Status, CategoryData? Data = null, string? Code = null);
