namespace OfficeSupply.Contracts.Administration;

public sealed record WarehouseAssignmentResponse(Guid WarehouseId, string WarehouseCode, string WarehouseName,
    Guid? DepartmentId, string? DepartmentName, bool IsActive);
