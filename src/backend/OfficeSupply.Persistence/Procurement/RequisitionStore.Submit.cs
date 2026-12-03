using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class RequisitionStore
{
    public Task<RequisitionResult> ChangeSubmissionAsync(RequisitionOwnerAction action, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => ChangeSubmissionOnceAsync(action, token), token);

    private async Task<RequisitionResult> ChangeSubmissionOnceAsync(RequisitionOwnerAction command, CancellationToken token)
    {
        var (operation, permission, source) = command.Operation switch
        {
            RequisitionOwnerOperation.Submit => (RequisitionPermissions.Submit, RequisitionPermissions.Submit, RequisitionStatus.Draft),
            RequisitionOwnerOperation.EditReturned => ("requisitions.edit-returned", RequisitionPermissions.Edit, RequisitionStatus.Returned),
            RequisitionOwnerOperation.Cancel => (RequisitionPermissions.Cancel, RequisitionPermissions.Cancel, (RequisitionStatus?)null),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        var submitting = command.Operation == RequisitionOwnerOperation.Submit;
        var cancelling = command.Operation == RequisitionOwnerOperation.Cancel;
        // Locate the immutable cycle without taking a requisition lock ahead of the cycle lock.
        var cycleId = await db.Set<Requisition>().AsNoTracking().Where(row => row.Id == command.Id)
            .Select(row => (Guid?)row.CycleId).SingleOrDefaultAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var key = command.Key.ToString("D");
        await idempotency.LockAsync(command.ActorId, operation, key, token);

        if (!(await permissions.GetScopesAsync(command.ActorId, permission, token)).Contains(PermissionScope.Own) ||
            await permissions.GetActiveDepartmentAsync(command.ActorId, token) is not { } department)
        {
            return new(403);
        }

        if (cycleId is null || await OrderCycleWriteLocks.ById(db, cycleId.Value).SingleOrDefaultAsync(token) is not { } cycle ||
            await LockOwnedAsync(command.Id, command.ActorId, department, token) is not { } requisition)
        {
            return new(404);
        }

        var hash = IdempotencyStore.Hash(new { operation, command.Id, command.Version, command.Reason });
        if (await idempotency.FindActiveAsync(command.ActorId, operation, key, clock.GetUtcNow(), token) is { } cached)
        {
            return CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash)
                ? new(cached.StatusCode, JsonSerializer.Deserialize<RequisitionDetail>(cached.ResponseJson ?? "null") ??
                    throw new InvalidOperationException("The requisition replay has no response."))
                : new(409, Code: "IDEMPOTENCY_CONFLICT");
        }

        if (!RowVersions.Matches(db, requisition, command.Version))
            return new(412, Code: "CONCURRENCY_CONFLICT");
        if (cancelling ? !requisition.CanCancel() : requisition.Status != source || cycle.Status != OrderCycleStatus.Open)
            return new(409, Code: "INVALID_STATE");
        if (cancelling && !await RequisitionCancellationBoundary.CanCancelAsync(db, requisition.Id, token))
            return new(409, Code: "REQUISITION_DOWNSTREAM_BLOCKED",
                Detail: "The server cannot verify that this requisition has no reservation, purchase or issue dependencies.");
        if (submitting && (!requisition.HasSubmittableContent() || !await CurrentUnitsMatchAsync(requisition, token)))
            return new(409, Code: "REQUISITION_ITEMS_NOT_SUBMITTABLE");

        // Serializable reads protect the eligible set, including manager insertions and permission removals, through commit.
        var approvers = submitting
            ? await EligibleManagers().Where(manager => manager.DepartmentId == department && manager.UserId != requisition.RequestedBy)
                .OrderBy(manager => manager.UserId).Select(manager => manager.UserId).Take(2).ToArrayAsync(token)
            : [];
        var now = clock.GetUtcNow().ToUniversalTime();
        if (!cancelling && !cycle.IsSubmissionWindowOpen(now)) return new(409, Code: "DEADLINE_EXCEEDED");
        if (submitting && approvers.Length != 1)
            return new(409, Code: approvers.Length == 0 ? "NO_ELIGIBLE_APPROVER" : "AMBIGUOUS_APPROVER");

        var before = WorkflowSnapshot(requisition);
        ApprovalAction history;
        if (submitting)
        {
            requisition.Submit(command.ActorId, approvers[0], now);
            history = new ApprovalAction(requisition, command.Reason);
            outbox.Stage(new("requisition.submitted", 1, requisition.Id, history.Id, approvers[0], now, command.ActorId),
                new { requisition.Number, Status = requisition.Status.ToString() }, token);
        }
        else if (cancelling)
        {
            history = requisition.Cancel(command.ActorId, command.Reason ?? throw new InvalidOperationException("Cancellation requires a reason."), now);
            if (requisition.AssignedApproverId is { } recipient)
            {
                outbox.Stage(new("requisition.cancelled", 1, requisition.Id, history.Id, recipient, now, command.ActorId),
                    new { requisition.Number, Status = requisition.Status.ToString() }, token);
            }
        }
        else
        {
            history = requisition.EditReturned(command.ActorId, command.Reason, now);
        }

        db.Add(history);
        db.AuditLogs.Add(new AuditLog
        {
            Id = submitting ? history.Id : Guid.CreateVersion7(),
            ActorId = command.ActorId,
            Action = operation,
            ResourceType = nameof(Requisition),
            ResourceId = requisition.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            Reason = command.Reason,
            BeforeJson = before,
            AfterJson = WorkflowSnapshot(requisition, submitting)
        });

        try
        {
            await db.SaveChangesAsync(token);
            var response = await DetailAsync(db.Set<Requisition>().AsNoTracking().Where(row => row.Id == command.Id), command.Id, token)
                ?? throw new InvalidOperationException("The updated requisition is missing.");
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

    private async Task<bool> CurrentUnitsMatchAsync(Requisition requisition, CancellationToken token)
    {
        var valid = await (from line in db.Set<RequisitionItem>()
                           join product in db.Products on line.ProductId equals product.Id
                           join unit in db.UnitsOfMeasure on line.UnitOfMeasureId equals unit.Id
                           where line.RequisitionId == requisition.Id && product.IsActive && unit.IsActive &&
                               product.UnitOfMeasureId == line.UnitOfMeasureId
                           select line.Id).CountAsync(token);
        return valid == requisition.Items.Count;
    }

    private IQueryable<DepartmentManager> EligibleManagers()
    {
        var scopes = from role in db.UserRoles
                     join grant in db.RolePermissions on role.RoleId equals grant.RoleId
                     join permission in db.Permissions on grant.PermissionId equals permission.Id
                     where permission.Key == RequisitionPermissions.Approve
                     select new { role.UserId, grant.Scope };
        return from manager in db.DepartmentManagers
               join user in db.Users on manager.UserId equals user.Id
               join employee in db.Employees on user.EmployeeId equals (Guid?)employee.Id
               join department in db.Departments on manager.DepartmentId equals department.Id
               where user.IsActive && !user.MustChangePassword &&
                   employee.IsActive && department.IsActive && employee.DepartmentId == department.Id &&
                   scopes.Any(scope => scope.UserId == user.Id && scope.Scope == PermissionScope.Assigned) &&
                   scopes.Any(scope => scope.UserId == user.Id && scope.Scope == PermissionScope.Department)
               select manager;
    }

    private static string WorkflowSnapshot(Requisition row, bool captureSubmittedProducts = false) => JsonSerializer.Serialize(new
    {
        row.Number,
        row.DepartmentId,
        row.CycleId,
        Status = row.Status.ToString(),
        row.AssignedApproverId,
        row.SubmittedAt,
        SubmittedProductIds = captureSubmittedProducts ? row.Items.Select(item => item.ProductId).ToArray() : null
    });
}
