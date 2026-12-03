using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionData(Guid Id, string Number, Guid CycleId, Guid DepartmentId, Guid RequestedBy,
    RequisitionStatus Status, Guid? AssignedApproverId, DateTimeOffset? SubmittedAt, DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt, string Version, string CycleCode, string DepartmentCode, string DepartmentName);
