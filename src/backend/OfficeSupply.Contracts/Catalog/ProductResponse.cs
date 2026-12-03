namespace OfficeSupply.Contracts.Catalog;

public sealed record ProductResponse(Guid Id, string Code, string Name, Guid CategoryId, string CategoryName,
    bool CategoryIsActive, Guid UnitOfMeasureId, string UnitOfMeasureName, bool UnitOfMeasureIsActive,
    string? Description, string MinimumStockLevel, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt,
    string Version);
