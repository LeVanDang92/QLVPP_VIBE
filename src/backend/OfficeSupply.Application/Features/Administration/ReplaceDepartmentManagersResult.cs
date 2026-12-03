namespace OfficeSupply.Application.Features.Administration;

public sealed record ReplaceDepartmentManagersResult(ReplaceDepartmentManagersStatus Status, DepartmentManagers? Data = null);
