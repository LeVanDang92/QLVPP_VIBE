namespace OfficeSupply.Application.Outbox;

public sealed record OutboxPayload<TData>(int SchemaVersion, Guid ResourceId, Guid OccurrenceId,
    Guid RecipientUserId, DateTimeOffset OccurredAt, TData Data);
