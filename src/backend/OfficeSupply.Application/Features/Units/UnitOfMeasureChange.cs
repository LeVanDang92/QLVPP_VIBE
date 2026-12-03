namespace OfficeSupply.Application.Features.Units;

public sealed record UnitOfMeasureChange(Guid Actor, string CorrelationId, Guid? Id = null, string? Code = null,
    string? Name = null, byte[]? Version = null, Guid? Key = null);
