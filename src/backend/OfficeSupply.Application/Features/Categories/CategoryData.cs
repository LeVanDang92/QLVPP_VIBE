namespace OfficeSupply.Application.Features.Categories;

public sealed record CategoryData(Guid Id, string Code, string Name, bool IsActive, DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt, string Version);
