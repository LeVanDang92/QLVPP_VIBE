using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Administration;

public sealed record AdministrationDetailResponse(Guid Id, string Name, string Version, string? Code, string? Email,
    bool? IsActive, Guid? DepartmentId, Guid? EmployeeId, Guid[]? RoleIds, PermissionGrantRequest[]? Grants,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WarehouseAssignmentResponse[]? WarehouseAssignments = null);
