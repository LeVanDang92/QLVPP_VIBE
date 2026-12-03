using OfficeSupply.Application.Outbox;

namespace OfficeSupply.Persistence.Outbox;

internal sealed class SqlOutboxWriter(OfficeSupplyDbContext db, TimeProvider clock) : IOutboxWriter
{
    public void Stage<TData>(OutboxEvent message, TData data, CancellationToken cancellationToken) where TData : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Staging an outbox event requires the caller's active database transaction.");
        }

        var (eventKey, payload) = OutboxContent.Create(message, data);
        var now = clock.GetUtcNow().ToUniversalTime();
        db.Set<OutboxMessage>().Add(new OutboxMessage
        {
            Id = Guid.CreateVersion7(now),
            EventKey = eventKey,
            Type = message.Type,
            Payload = payload,
            Status = OutboxStatus.Pending,
            NextAttemptAt = message.AvailableAt is { } available && available > now ? available.ToUniversalTime() : now,
            CreatedAt = now,
            CreatedBy = message.ActorId
        });
    }
}
