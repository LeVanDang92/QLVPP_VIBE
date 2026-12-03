namespace OfficeSupply.Application.Outbox;

public sealed record OutboxEvent(string Type, int SchemaVersion, Guid ResourceId, Guid OccurrenceId,
    Guid RecipientUserId, DateTimeOffset OccurredAt, Guid? ActorId = null, DateTimeOffset? AvailableAt = null);
