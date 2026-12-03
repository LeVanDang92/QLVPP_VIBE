namespace OfficeSupply.Persistence.Outbox;

internal sealed class OutboxMessage
{
    public Guid Id { get; init; }
    public required string EventKey { get; init; }
    public required string Type { get; init; }
    public required string Payload { get; init; }
    public OutboxStatus Status { get; init; }
    public int Attempts { get; init; }
    public DateTimeOffset NextAttemptAt { get; init; }
    public DateTimeOffset? LeaseUntil { get; init; }
    public Guid? LeaseId { get; init; }
    public DateTimeOffset? SentAt { get; init; }
    public string? LastError { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}
