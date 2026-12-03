namespace OfficeSupply.Application.Features.Products;

public sealed record ProductData(Guid Id, string Code, string Name, Guid CategoryId, string CategoryName,
    bool CategoryIsActive, Guid UnitOfMeasureId, string UnitOfMeasureName, bool UnitOfMeasureIsActive,
    string? Description, string MinimumStockLevel, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt,
    string Version);
