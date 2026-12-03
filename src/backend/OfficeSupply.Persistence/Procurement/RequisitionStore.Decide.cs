using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class RequisitionStore
{
    public Task<RequisitionResult> DecideAsync(RequisitionDecision decision, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => DecideOnceAsync(decision, token), token);

    private async Task<RequisitionResult> DecideOnceAsync(RequisitionDecision command, CancellationToken token)
    {
        var (operation, eventType) = command.Decision switch
        {
            ApprovalDecision.Approve => ("requisition.approve", "requisition.approved"),
            ApprovalDecision.Reject => ("requisition.reject", "requisition.rejected"),
            ApprovalDecision.Return => ("requisition.return", "requisition.returned"),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var key = command.Key.ToString("D");
        await idempotency.LockAsync(command.ActorId, operation, key, token);

        var grants = await permissions.GetScopesAsync(command.ActorId, RequisitionPermissions.Approve, token);
        if (!grants.Contains(PermissionScope.Assigned) || !grants.Contains(PermissionScope.Department))
            return new(403);

        var requisition = await db.Set<Requisition>().FromSql($"""
            SELECT * FROM [procurement].[Requisitions] WITH (UPDLOCK, ROWLOCK, INDEX(PK_Requisitions)) WHERE [Id] = {command.Id}
            """).Where(row => row.AssignedApproverId == command.ActorId && row.RequestedBy != command.ActorId)
            .SingleOrDefaultAsync(token);
        if (requisition is null || !await EligibleManagers().AnyAsync(manager =>
                manager.UserId == command.ActorId && manager.DepartmentId == requisition.DepartmentId, token))
            return new(404);

        var hash = IdempotencyStore.Hash(new { operation, command.Id, command.Version, command.Reason });
        if (await idempotency.FindActiveAsync(command.ActorId, operation, key, clock.GetUtcNow(), token) is { } cached)
        {
            return CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash)
                ? new(cached.StatusCode, JsonSerializer.Deserialize<RequisitionDetail>(cached.ResponseJson ?? "null") ??
                    throw new InvalidOperationException("The decision replay has no response."))
                : new(409, Code: "IDEMPOTENCY_CONFLICT");
        }

        if (!RowVersions.Matches(db, requisition, command.Version))
            return new(412, Code: "CONCURRENCY_CONFLICT");
        if (requisition.Status != RequisitionStatus.PendingApproval)
            return new(409, Code: "INVALID_STATE");

        var now = clock.GetUtcNow().ToUniversalTime();
        var before = WorkflowSnapshot(requisition);
        var history = command.Decision switch
        {
            ApprovalDecision.Approve => requisition.Approve(command.ActorId, command.Reason, now),
            ApprovalDecision.Reject => requisition.Reject(command.ActorId, command.Reason, now),
            _ => requisition.ReturnForCorrection(command.ActorId, command.Reason, now)
        };
        db.Add(history);
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = command.ActorId,
            Action = operation,
            ResourceType = nameof(Requisition),
            ResourceId = requisition.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            Reason = history.Reason,
            BeforeJson = before,
            AfterJson = WorkflowSnapshot(requisition)
        });
        outbox.Stage(new(eventType, 1, requisition.Id, history.Id, requisition.RequestedBy, now, command.ActorId),
            new { requisition.Number, Status = requisition.Status.ToString() }, token);

        try
        {
            await db.SaveChangesAsync(token);
            var response = await DetailAsync(db.Set<Requisition>().AsNoTracking().Where(row => row.Id == command.Id), command.Id, token)
                ?? throw new InvalidOperationException("The decided requisition is missing.");
            idempotency.Record(command.ActorId, operation, key, hash, 200, response, command.Id, now);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(200, response);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
    }
}
