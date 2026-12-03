namespace OfficeSupply.Contracts.Administration;

public sealed record AuditLogResponse(Guid Id, Guid? ActorId, string Action, string ResourceType, Guid? ResourceId,
    DateTimeOffset OccurredAt, string CorrelationId, string? BeforeJson, string? AfterJson, string? Reason);
