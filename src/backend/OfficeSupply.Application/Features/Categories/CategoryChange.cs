namespace OfficeSupply.Application.Features.Categories;

public sealed record CategoryChange(Guid Actor, string CorrelationId, Guid? Id = null, string? Code = null,
    string? Name = null, byte[]? Version = null, Guid? Key = null);
