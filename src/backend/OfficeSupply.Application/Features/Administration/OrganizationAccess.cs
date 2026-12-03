namespace OfficeSupply.Application.Features.Administration;

public sealed record OrganizationAccess(bool AllDepartments, Guid? DepartmentId);
