namespace OfficeSupply.Application.Features.Administration;

public sealed record AdministrationAuditEntry(Guid Id, Guid? ActorId, string Action, string ResourceType,
    Guid? ResourceId, DateTimeOffset OccurredAt, string CorrelationId, string? BeforeJson, string? AfterJson, string? Reason);
