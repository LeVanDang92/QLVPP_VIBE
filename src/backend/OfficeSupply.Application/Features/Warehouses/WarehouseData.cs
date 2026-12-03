namespace OfficeSupply.Application.Features.Warehouses;

public sealed record WarehouseData(Guid Id, string Code, string Name, Guid? DepartmentId, string? DepartmentName,
    bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string Version);
