namespace OfficeSupply.Application.Features.Administration;

public sealed record DepartmentManagers(Guid DepartmentId, IReadOnlyList<Guid> ManagerUserIds, byte[] Version);
