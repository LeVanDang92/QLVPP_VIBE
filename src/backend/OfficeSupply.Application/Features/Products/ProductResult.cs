namespace OfficeSupply.Application.Features.Products;

public sealed record ProductResult(int Status, ProductData? Data = null, string? Code = null);
