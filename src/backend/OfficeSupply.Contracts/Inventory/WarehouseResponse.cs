namespace OfficeSupply.Contracts.Inventory;

public sealed record WarehouseResponse(Guid Id, string Code, string Name, Guid? DepartmentId, string? DepartmentName,
    bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string Version);
