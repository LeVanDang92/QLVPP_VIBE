namespace OfficeSupply.Persistence.Outbox;

internal enum OutboxStatus
{
    Pending,
    Processing,
    Sent,
    DeadLetter
}
