namespace OfficeSupply.Application.Features.Units;

public sealed record UnitOfMeasureData(Guid Id, string Code, string Name, bool IsActive, DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt, string Version);
