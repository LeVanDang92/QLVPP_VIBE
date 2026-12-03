namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionOwnerAction(Guid ActorId, string CorrelationId, Guid Id, Guid Key, byte[] Version,
    string? Reason, RequisitionOwnerOperation Operation);
