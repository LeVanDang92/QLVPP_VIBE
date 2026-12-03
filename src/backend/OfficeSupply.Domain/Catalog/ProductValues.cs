namespace OfficeSupply.Domain.Catalog;

public sealed record ProductValues(string Code, string Name, Guid CategoryId, Guid UnitOfMeasureId, string? Description,
    decimal MinimumStockLevel);
