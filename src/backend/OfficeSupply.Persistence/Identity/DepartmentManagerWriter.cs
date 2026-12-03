using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Persistence.Identity;

internal sealed class DepartmentManagerWriter(
    OfficeSupplyDbContext db, IPermissionReader permissions, TimeProvider time) : IDepartmentManagerWriter
{
    public async Task<ReplaceDepartmentManagersResult> ReplaceAsync(ReplaceDepartmentManagersCommand command, CancellationToken token)
    {
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token)
            : null;
        await AdministrationWriter.LockAsync(db, token);

        var scopes = await permissions.GetScopesAsync(command.ActorId, AdministrationPermissions.Organization, token);
        if (scopes.Length == 0)
        {
            return new(ReplaceDepartmentManagersStatus.Forbidden);
        }

        var all = scopes.Contains(PermissionScope.All);
        var ownDepartment = !all && scopes.Contains(PermissionScope.Department)
            ? await permissions.GetActiveDepartmentAsync(command.ActorId, token)
            : null;
        var department = await db.Departments.SingleOrDefaultAsync(item =>
            item.Id == command.DepartmentId && (all || item.Id == ownDepartment), token);
        if (department is null)
        {
            return new(ReplaceDepartmentManagersStatus.NotFound);
        }

        var rowVersion = db.Entry(department).Property<byte[]>("RowVersion");
        if (rowVersion.CurrentValue is not { } currentVersion || !currentVersion.SequenceEqual(command.Version))
        {
            return new(ReplaceDepartmentManagersStatus.Stale);
        }

        var desired = command.ManagerUserIds.Distinct().Order().ToArray();
        if (desired.Length != command.ManagerUserIds.Count || (desired.Length > 0 && !department.IsActive))
        {
            return new(ReplaceDepartmentManagersStatus.InvalidManagers);
        }

        if (desired.Length > 0)
        {
            var eligible = await (
                from user in db.Users
                join employee in db.Employees on user.EmployeeId equals (Guid?)employee.Id
                join link in db.UserRoles on user.Id equals link.UserId
                join grant in db.RolePermissions on link.RoleId equals grant.RoleId
                join permission in db.Permissions on grant.PermissionId equals permission.Id
                where desired.Contains(user.Id) && user.IsActive && employee.IsActive && employee.DepartmentId == department.Id &&
                    permission.Key == "requisitions.approve" && grant.Scope == PermissionScope.Assigned
                select user.Id).Distinct().CountAsync(token);
            if (eligible != desired.Length)
            {
                return new(ReplaceDepartmentManagersStatus.InvalidManagers);
            }
        }

        var existing = await db.DepartmentManagers.Where(manager => manager.DepartmentId == department.Id).ToListAsync(token);
        var previous = existing.Select(manager => manager.UserId).Order().ToArray();
        if (previous.SequenceEqual(desired))
        {
            return new(ReplaceDepartmentManagersStatus.Updated, new DepartmentManagers(department.Id, desired, currentVersion));
        }

        db.DepartmentManagers.RemoveRange(existing.Where(manager => !desired.Contains(manager.UserId)));
        db.DepartmentManagers.AddRange(desired.Except(previous).Select(id => new DepartmentManager(department.Id, id)));

        var now = time.GetUtcNow();
        department.RecordManagerAssignmentChange(now, command.ActorId);
        db.Entry(department).Property(item => item.UpdatedAt).IsModified = true;
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = command.ActorId,
            Action = "department.managers.replace",
            ResourceType = "Department",
            ResourceId = department.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            BeforeJson = JsonSerializer.Serialize(previous),
            AfterJson = JsonSerializer.Serialize(desired)
        });

        try
        {
            await db.SaveChangesAsync(token);
            if (transaction is not null)
            {
                await transaction.CommitAsync(token);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(ReplaceDepartmentManagersStatus.Stale);
        }

        return new(ReplaceDepartmentManagersStatus.Updated, new DepartmentManagers(department.Id, desired,
            rowVersion.CurrentValue ?? throw new InvalidOperationException("The department version was not generated.")));
    }
}
