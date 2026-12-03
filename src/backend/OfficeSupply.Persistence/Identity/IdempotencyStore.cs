using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace OfficeSupply.Persistence.Identity;

internal sealed class IdempotencyStore(OfficeSupplyDbContext db)
{
    internal static byte[] Hash<T>(T value) => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value));

    internal async Task<IdempotencyRecord?> FindActiveAsync(Guid actor, string operation, string key,
        DateTimeOffset now, CancellationToken token)
    {
        var record = await db.Set<IdempotencyRecord>().FindAsync([actor, operation, key], token);
        return await RemoveIfExpiredAsync(record, now, token);
    }

    // LockAsync serializes this exact intent even when the row is missing.
    // An index gap under Serializable would also block unrelated keys.
    internal async Task<IdempotencyRecord?> FindActiveUnderKeyLockAsync(Guid actor, string operation, string key,
        DateTimeOffset now, CancellationToken token)
    {
        var record = await db.Set<IdempotencyRecord>().FromSql($"""
            SELECT * FROM [system].[IdempotencyRecords]
            WITH (READCOMMITTEDLOCK, FORCESEEK (PK_IdempotencyRecords (UserId, Operation, [Key])))
            WHERE UserId={actor} AND Operation={operation} AND [Key]={key}
            """).AsNoTracking().SingleOrDefaultAsync(token);
        return await RemoveIfExpiredAsync(record, now, token);
    }

    private async Task<IdempotencyRecord?> RemoveIfExpiredAsync(IdempotencyRecord? record,
        DateTimeOffset now, CancellationToken token)
    {
        if (record is null || record.ExpiresAt > now)
        {
            return record;
        }

        db.Remove(record);
        await db.SaveChangesAsync(token);
        return null;
    }

    internal void Record<T>(Guid actor, string operation, string key, byte[] hash, int status,
        T data, Guid? resourceId, DateTimeOffset now, byte[]? passwordFingerprint = null) =>
        db.Add(new IdempotencyRecord
        {
            UserId = actor,
            Operation = operation,
            Key = key,
            RequestHash = hash,
            StatusCode = status,
            ResponseJson = JsonSerializer.Serialize(data),
            ResourceId = resourceId,
            CreatedAt = now,
            ExpiresAt = now.AddDays(7),
            ProtectedPasswordFingerprint = passwordFingerprint
        });

    internal Task LockAsync(Guid actor, string operation, string key, CancellationToken token)
    {
        var resource = $"QLVPP:Idempotency:{actor:D}:{operation}:{key}";
        return db.Database.ExecuteSqlAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {resource}, @LockMode = N'Exclusive',
                @LockOwner = N'Transaction', @LockTimeout = 10000;
            IF @result < 0 THROW 50001, 'Could not lock idempotency key.', 1;
            """, token);
    }
}
