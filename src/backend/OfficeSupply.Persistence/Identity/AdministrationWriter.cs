using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Persistence.Identity;

internal sealed class AdministrationWriter(OfficeSupplyDbContext db, IPermissionReader permissions,
    IdentityAdministration identity, OrganizationAdministration organization, IAdministrationPasswordFingerprint passwords,
    IdempotencyStore idempotency, TimeProvider time) : IAdministrationWriter
{
    public Task<AdministrationResult> ExecuteAsync(AdministrationChange change, CancellationToken token) =>
        change.Operation == "user.warehouses" && change.IdempotencyKey.HasValue && db.Database.CurrentTransaction is null
            ? SqlDeadlockRetry.RunAsync(db, () => ExecuteOnceAsync(change, token), token)
            : ExecuteOnceAsync(change, token);

    private async Task<AdministrationResult> ExecuteOnceAsync(AdministrationChange change, CancellationToken token)
    {
        var isOrganization = change.Operation.StartsWith("department.", StringComparison.Ordinal) ||
            change.Operation.StartsWith("employee.", StringComparison.Ordinal);
        var permission = isOrganization ? AdministrationPermissions.Organization : AdministrationPermissions.Identity;
        var isRead = change.Operation.EndsWith(".detail", StringComparison.Ordinal);
        if (change.Operation == "user.warehouses")
        {
            var warehouses = WarehouseAssignmentSet.Canonicalize(change.WarehouseIds);
            if (warehouses is null)
            {
                return new(400, Code: "INVALID_WAREHOUSE_ASSIGNMENTS");
            }

            change = change with { WarehouseIds = warehouses };
        }
        var ambient = isRead ? null : db.Database.CurrentTransaction;
        await using var transaction = !isRead && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token)
            : null;
        const string savepoint = "AdministrationChange";
        if (ambient is not null)
        {
            await ambient.CreateSavepointAsync(savepoint, token);
        }

        var saved = false;
        try
        {
            if (!isRead)
            {
                await LockAsync(db, token);
            }

            var scopes = await permissions.GetScopesAsync(change.ActorId, permission, token);
            var all = scopes.Contains(PermissionScope.All);
            if (!all && (!isOrganization || !scopes.Contains(PermissionScope.Department)))
            {
                return new(403);
            }

            var department = all ? null : await permissions.GetActiveDepartmentAsync(change.ActorId, token);
            if (isOrganization)
            {
                var denial = await organization.CheckAccessAsync(change, all, department, token);
                if (denial is not null)
                {
                    return denial;
                }
            }
            else if (change.Operation == "user.warehouses" && change.Id is { } target)
            {
                var status = await identity.CheckWarehouseTargetAsync(change.ActorId, target, token);
                if (status != 200)
                {
                    return new(status);
                }
            }

            var key = change.IdempotencyKey?.ToString("D");
            byte[]? hash = null;
            var normalized = change with
            {
                CorrelationId = "",
                InitialPassword = null,
                RoleIds = change.RoleIds?.Order().ToArray(),
                Grants = change.Grants?.OrderBy(grant => grant.Permission, StringComparer.Ordinal)
                    .ThenBy(grant => grant.Scope).ToArray()
            };
            var now = time.GetUtcNow();
            if (key is not null)
            {
                hash = IdempotencyStore.Hash(normalized);
                var existing = await idempotency.FindActiveAsync(change.ActorId, change.Operation, key, now, token);
                if (existing is not null)
                {
                    if (!CryptographicOperations.FixedTimeEquals(existing.RequestHash, hash))
                    {
                        return new(409, Code: "IDEMPOTENCY_CONFLICT");
                    }

                    if (existing.ProtectedPasswordFingerprint is { } fingerprint &&
                        (change.InitialPassword is not { } password || !passwords.Matches(fingerprint, password)))
                    {
                        return new(409, Code: "IDEMPOTENCY_CONFLICT");
                    }

                    if (isOrganization && existing.ResourceId is { } replayId)
                    {
                        var denial = await organization.CheckAccessAsync(change with { Id = replayId }, all, department, token);
                        if (denial is not null)
                        {
                            return denial;
                        }
                    }
                    else if (!isOrganization && change.Operation != "user.warehouses" && !await identity.CanReplayAsync(change, token))
                    {
                        return new(403);
                    }

                    return new(existing.StatusCode, existing.ResponseJson is { } json
                        ? JsonSerializer.Deserialize<AdministrationDetail>(json)
                        : null);
                }

            }

            var result = isOrganization
                ? await organization.ExecuteAsync(change, now, token)
                : await identity.ExecuteAsync(change, now, token);
            if (result.Status >= 300 || isRead)
            {
                return result;
            }

            if (key is not null && hash is not null)
            {
                idempotency.Record(change.ActorId, change.Operation, key, hash, result.Status, result.Data,
                    result.Data?.Id, now, change.InitialPassword is { } password ? passwords.Protect(password) : null);
            }

            await db.SaveChangesAsync(token);
            if (transaction is not null)
            {
                await transaction.CommitAsync(token);
            }

            saved = true;
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return new(409, Code: "DUPLICATE_VALUE");
        }
        finally
        {
            if (ambient is not null && !saved)
            {
                await ambient.RollbackToSavepointAsync(savepoint, CancellationToken.None);
                db.ChangeTracker.Clear();
            }
        }
    }

    internal static Task<int> LockAsync(OfficeSupplyDbContext context, CancellationToken token) =>
        context.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'QLVPP:InitialAdministrator',
                @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 10000;
            IF @result < 0 THROW 50001, 'Could not lock administration.', 1;
            """, token);

    internal static void Audit(OfficeSupplyDbContext context, AdministrationChange change, string resourceType, Guid id,
        DateTimeOffset now, object? before, object? after)
    {
        context.AuditLogs.Add(new AuditLog
        {
            ActorId = change.ActorId,
            Action = change.Operation,
            ResourceType = resourceType,
            ResourceId = id,
            OccurredAt = now,
            CorrelationId = change.CorrelationId,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = after is null ? null : JsonSerializer.Serialize(after)
        });
    }
}
