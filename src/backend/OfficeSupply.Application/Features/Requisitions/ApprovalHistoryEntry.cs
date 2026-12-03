using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.Requisitions;

public sealed record ApprovalHistoryEntry(Guid ActorId, RequisitionStatus FromStatus, RequisitionStatus ToStatus,
    string? Reason, DateTimeOffset OccurredAt);
