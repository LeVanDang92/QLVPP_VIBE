namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionDecision(Guid ActorId, string CorrelationId, Guid Id, Guid Key, byte[] Version,
    ApprovalDecision Decision, string? Reason);
