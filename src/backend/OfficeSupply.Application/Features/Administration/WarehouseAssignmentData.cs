namespace OfficeSupply.Application.Features.Administration;

public sealed record WarehouseAssignmentData
{
    public required Guid WarehouseId { get; init; }
    public required string WarehouseCode { get; init; }
    public required string WarehouseName { get; init; }
    public Guid? DepartmentId { get; init; }
    public string? DepartmentName { get; init; }
    public bool IsActive { get; init; }
}
