using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.Security;

public sealed class AccountAudit(OfficeSupplyDbContext db, TimeProvider time)
{
    internal async Task RecordAsync(string action, Guid? userId, string correlationId, CancellationToken token)
    {
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = userId,
            ResourceId = userId,
            ResourceType = "User",
            Action = action,
            CorrelationId = correlationId,
            OccurredAt = time.GetUtcNow()
        });
        await db.SaveChangesAsync(token);
    }
}
