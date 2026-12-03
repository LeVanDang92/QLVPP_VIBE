namespace OfficeSupply.Application.Features.Products;

public sealed record ProductChange(Guid Actor, string CorrelationId, Guid? Id = null, byte[]? Version = null, Guid? Key = null);
