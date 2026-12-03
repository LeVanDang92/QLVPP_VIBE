namespace OfficeSupply.Contracts.Procurement;

public sealed record ApprovalHistoryResponse(Guid ActorId, string FromStatus, string ToStatus,
    string? Reason, DateTimeOffset OccurredAt);
