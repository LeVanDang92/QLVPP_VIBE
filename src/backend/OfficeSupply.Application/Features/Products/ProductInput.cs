namespace OfficeSupply.Application.Features.Products;

public sealed record ProductInput(string Code, string Name, Guid CategoryId, Guid UnitOfMeasureId, string? Description,
    string MinimumStockLevel);
