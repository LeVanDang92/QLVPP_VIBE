namespace OfficeSupply.Application.Outbox;

public interface IOutboxWriter
{
    /// <summary>Stages an event in the caller's active transaction. The caller saves and commits it.</summary>
    void Stage<TData>(OutboxEvent message, TData data, CancellationToken cancellationToken) where TData : class;
}
