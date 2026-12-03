namespace OfficeSupply.Application.Features.Warehouses;

public sealed record WarehouseScope(bool Granted, bool All, Guid? DepartmentId, Guid? AssignedUserId = null)
{
    public bool Includes(Guid? departmentId) =>
        All || (DepartmentId is not null && DepartmentId == departmentId);
}
