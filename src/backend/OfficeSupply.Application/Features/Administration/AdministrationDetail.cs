namespace OfficeSupply.Application.Features.Administration;

public sealed record AdministrationDetail(Guid Id, string Name, string Version, string? Code = null,
    string? Email = null, bool? IsActive = null, Guid? DepartmentId = null, Guid? EmployeeId = null,
    Guid[]? RoleIds = null, AdministrationGrant[]? Grants = null, WarehouseAssignmentData[]? WarehouseAssignments = null);
