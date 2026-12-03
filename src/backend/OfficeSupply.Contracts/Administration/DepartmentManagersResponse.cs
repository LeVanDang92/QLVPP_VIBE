namespace OfficeSupply.Contracts.Administration;

public sealed record DepartmentManagersResponse(Guid DepartmentId, IReadOnlyList<Guid> ManagerUserIds, string Version,
    AdministrationPageResponse? Candidates = null);
