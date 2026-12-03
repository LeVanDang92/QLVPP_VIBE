namespace OfficeSupply.Application.Features.Administration;

public sealed record ReplaceDepartmentManagersCommand(
    Guid DepartmentId, Guid ActorId, IReadOnlyList<Guid> ManagerUserIds, byte[] Version, string CorrelationId);
