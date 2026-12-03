namespace OfficeSupply.Contracts.Catalog;

public sealed record UnitOfMeasureResponse(Guid Id, string Code, string Name, bool IsActive, DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt, string Version);
