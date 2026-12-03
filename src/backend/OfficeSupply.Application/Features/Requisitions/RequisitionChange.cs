using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionChange(Guid ActorId, string CorrelationId, Guid? Id, Guid? CycleId,
    Guid? DepartmentId, Guid? Key, byte[]? Version, string? Notes, IReadOnlyList<RequisitionLine> Lines);
