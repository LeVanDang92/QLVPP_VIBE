namespace OfficeSupply.Application.Features.Warehouses;

public sealed record WarehouseChange(Guid Actor, string CorrelationId, Guid? Id = null, string? Code = null,
    string? Name = null, Guid? DepartmentId = null, byte[]? Version = null, Guid? Key = null);
