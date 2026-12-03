using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Persistence.Inventory;
using static OfficeSupply.Persistence.Identity.AdministrationWriter;

namespace OfficeSupply.Persistence.Identity;

internal sealed class IdentityAdministration(
    OfficeSupplyDbContext db, UserManager<ApplicationUser> users, RoleManager<ApplicationRole> roles)
{
    private const string AdministratorRole = "SYSTEMADMIN";

    internal Task<AdministrationResult> ExecuteAsync(AdministrationChange change, DateTimeOffset now, CancellationToken token) =>
        change.Operation switch
        {
            "user.warehouses" => ReplaceWarehouseAssignmentsAsync(change, now, token),
            _ when change.Operation.StartsWith("user.", StringComparison.Ordinal) => UserAsync(change, now, token),
            _ => RoleAsync(change, now, token)
        };

    internal async Task<int> CheckWarehouseTargetAsync(Guid actor, Guid target, CancellationToken token)
    {
        if (!await db.Users.AnyAsync(user => user.Id == target, token))
        {
            return 404;
        }

        var roleIds = await db.UserRoles.Where(link => link.UserId == target).Select(link => link.RoleId).ToArrayAsync(token);
        return await CanDelegateAsync(actor, roleIds, [], token) ? 200 : 404;
    }

    private async Task<AdministrationResult> ReplaceWarehouseAssignmentsAsync(AdministrationChange change, DateTimeOffset now,
        CancellationToken token)
    {
        if (change.Id is not { } target || change.WarehouseIds is not { } desired)
        {
            return new(400, Code: "INVALID_WAREHOUSE_ASSIGNMENTS");
        }

        var row = await db.Users.SingleAsync(user => user.Id == target, token);
        if (!RowVersions.Matches(db, row, change.Version))
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }

        var roles = await db.UserRoles.Where(link => link.UserId == target).Select(link => link.RoleId).ToArrayAsync(token);
        var links = await db.UserWarehouseAssignments.Where(link => link.UserId == target).ToArrayAsync(token);
        var before = links.Select(link => link.WarehouseId).Order().ToArray();
        var added = desired.Except(before).ToArray();
        var requested = desired.ToHashSet();
        var removed = links.Where(link => !requested.Contains(link.WarehouseId)).ToArray();
        if (added.Length != 0 || removed.Length != 0)
        {
            if (added.Length != 0)
            {
                if (!row.IsActive)
                {
                    return new(409, Code: "INACTIVE_ASSIGNMENT_USER");
                }

                var activeStates = await WarehouseWriteLocks.Rows(db).AsNoTracking()
                    .Where(warehouse => added.Contains(warehouse.Id))
                    .OrderBy(warehouse => warehouse.Id)
                    .Select(warehouse => warehouse.IsActive)
                    .ToArrayAsync(token);
                if (activeStates.Length != added.Length || activeStates.Contains(false))
                {
                    return new(400, Code: "INVALID_ASSIGNMENT_WAREHOUSE");
                }
            }

            db.UserWarehouseAssignments.RemoveRange(removed);
            db.UserWarehouseAssignments.AddRange(added.Select(warehouse => new UserWarehouseAssignment(target, warehouse)));
            row.PermissionVersion++;
            row.UpdatedAt = now;
            row.UpdatedBy = change.ActorId;
            Audit(db, change, "User", target, now, new { WarehouseIds = before }, new { WarehouseIds = desired });
            var update = await users.UpdateAsync(row);
            if (!update.Succeeded)
            {
                return IdentityFailure(update);
            }
        }

        var assignments = await WarehouseAssignmentQueries.ReadAsync(db, target, token);
        return new(200, Detail(row, roles) with { WarehouseAssignments = assignments });
    }

    internal async Task<bool> CanReplayAsync(AdministrationChange change, CancellationToken token)
    {
        if (change.Id is not { } id)
        {
            return true;
        }

        var current = await db.UserRoles.Where(link => link.UserId == id).Select(link => link.RoleId).ToArrayAsync(token);
        return await CanDelegateAsync(change.ActorId, current.Concat(change.RoleIds ?? []).Distinct().ToArray(), [], token);
    }

    private async Task<AdministrationResult> UserAsync(AdministrationChange change, DateTimeOffset now, CancellationToken token)
    {
        var row = change.Id is { } id ? await db.Users.SingleOrDefaultAsync(item => item.Id == id, token) : null;
        if (change.Id is not null && row is null)
        {
            return new(404);
        }

        var links = row is null ? [] : await db.UserRoles.Where(link => link.UserId == row.Id).ToArrayAsync(token);
        var before = row is null ? null : Detail(row, links.Select(link => link.RoleId));
        if (change.Operation == "user.detail")
        {
            if (row is not null && before is not null &&
                await CanDelegateAsync(change.ActorId, links.Select(link => link.RoleId).ToArray(), [], token))
            {
                before = before with { WarehouseAssignments = await WarehouseAssignmentQueries.ReadAsync(db, row.Id, token) };
            }

            return new(200, before);
        }

        if (row is not null && !RowVersions.Matches(db, row, change.Version))
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }

        var existingIds = links.Select(link => link.RoleId).ToArray();
        var desiredIds = change.RoleIds ?? existingIds;
        if (desiredIds.Contains(Guid.Empty) || desiredIds.Distinct().Count() != desiredIds.Length ||
            await db.Roles.CountAsync(role => desiredIds.Contains(role.Id), token) != desiredIds.Length)
        {
            return new(400, Code: "INVALID_ROLE");
        }

        if (!await CanDelegateAsync(change.ActorId, existingIds.Concat(desiredIds).Distinct().ToArray(), [], token))
        {
            return new(403);
        }

        IdentityResult update;
        if (change.Operation == "user.deactivate" && row is not null)
        {
            if (await db.DepartmentManagers.AnyAsync(manager => manager.UserId == row.Id, token))
            {
                return new(409, Code: "ACTIVE_MANAGER_ASSIGNMENT");
            }

            row.IsActive = false;
            row.PermissionVersion++;
            row.UpdatedAt = now;
            row.UpdatedBy = change.ActorId;
            update = await users.UpdateSecurityStampAsync(row);
        }
        else if (change.Operation == "user.roles" && row is not null)
        {
            db.UserRoles.RemoveRange(links.Where(link => !desiredIds.Contains(link.RoleId)));
            db.UserRoles.AddRange(desiredIds.Except(existingIds)
                .Select(roleId => new IdentityUserRole<Guid> { UserId = row.Id, RoleId = roleId }));
            row.PermissionVersion++;
            row.UpdatedAt = now;
            row.UpdatedBy = change.ActorId;
            update = await users.UpdateAsync(row);
        }
        else if (change.Name is { } name && change.Email is { } email)
        {
            if (change.EmployeeId is { } employeeId &&
                !await (from employee in db.Employees
                        join department in db.Departments on employee.DepartmentId equals department.Id
                        where employee.Id == employeeId && employee.IsActive && department.IsActive
                        select employee.Id).AnyAsync(token))
            {
                return new(400, Code: "INVALID_EMPLOYEE");
            }

            if (row is null && change.InitialPassword is { } password)
            {
                row = new ApplicationUser
                {
                    UserName = name,
                    Email = email,
                    EmployeeId = change.EmployeeId,
                    CreatedAt = now,
                    CreatedBy = change.ActorId
                };
                update = await users.CreateAsync(row, password);
            }
            else if (row is not null)
            {
                if (row.EmployeeId != change.EmployeeId &&
                    await db.DepartmentManagers.AnyAsync(manager => manager.UserId == row.Id, token))
                {
                    return new(409, Code: "ACTIVE_MANAGER_ASSIGNMENT");
                }

                var changedEmail = !string.Equals(row.Email, email, StringComparison.OrdinalIgnoreCase);
                row.UserName = name;
                row.Email = email;
                row.EmployeeId = change.EmployeeId;
                row.UpdatedAt = now;
                row.UpdatedBy = change.ActorId;
                row.PermissionVersion++;
                if (changedEmail)
                {
                    row.EmailConfirmed = false;
                }

                update = changedEmail ? await users.UpdateSecurityStampAsync(row) : await users.UpdateAsync(row);
            }
            else
            {
                return new(400, Code: "VALIDATION_FAILED");
            }
        }
        else
        {
            return new(400, Code: "VALIDATION_FAILED");
        }

        if (!update.Succeeded)
        {
            return IdentityFailure(update);
        }

        if (change.Operation is "user.roles" or "user.deactivate" && !await HasActiveAdministratorAsync(token))
        {
            return new(409, Code: "LAST_ACTIVE_ADMINISTRATOR");
        }

        if (change.Operation == "user.roles" &&
            await HasIneligibleManagerAsync(db.Users.Where(user => user.Id == row.Id).Select(user => user.Id), token))
        {
            return new(409, Code: "ACTIVE_MANAGER_ASSIGNMENT");
        }

        var data = Detail(row, desiredIds);
        Audit(db, change, "User", row.Id, now, before, data);
        return new(change.Id is null ? 201 : 200, data);
    }

    private async Task<AdministrationResult> RoleAsync(AdministrationChange change, DateTimeOffset now, CancellationToken token)
    {
        var row = change.Id is { } id ? await db.Roles.SingleOrDefaultAsync(item => item.Id == id, token) : null;
        if (change.Id is not null && row is null)
        {
            return new(404);
        }

        var current = row is null ? [] : await GetGrantsAsync([row.Id], token);
        var before = row is null ? null : Detail(row, current);
        if (change.Operation == "role.detail")
        {
            return new(200, before);
        }

        if (row is not null && !RowVersions.Matches(db, row, change.Version))
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }

        var desired = change.Grants ?? current;
        if (row is not null && !await CanDelegateAsync(change.ActorId, [row.Id], desired, token))
        {
            return new(403);
        }

        IdentityResult update;
        if (change.Operation == "role.permissions" && row is not null)
        {
            var keys = desired.Select(grant => grant.Permission).Distinct(StringComparer.Ordinal).ToArray();
            var catalog = await db.Permissions.Where(permission => keys.Contains(permission.Key)).ToArrayAsync(token);
            var byKey = catalog.ToDictionary(permission => permission.Key, StringComparer.Ordinal);
            if (desired.Distinct().Count() != desired.Length || desired.Any(grant =>
                !Enum.IsDefined(grant.Scope) || !byKey.ContainsKey(grant.Permission)))
            {
                return new(400, Code: "INVALID_PERMISSION");
            }

            var links = await db.RolePermissions.Where(grant => grant.RoleId == row.Id).ToArrayAsync(token);
            var wanted = desired.Select(grant => (PermissionId: byKey[grant.Permission].Id, grant.Scope)).ToHashSet();
            db.RolePermissions.RemoveRange(links.Where(link => !wanted.Contains((link.PermissionId, link.Scope))));
            db.RolePermissions.AddRange(wanted.Except(links.Select(link => (link.PermissionId, link.Scope)))
                .Select(grant => new RolePermission(row.Id, grant.PermissionId, grant.Scope)));
            row.UpdatedAt = now;
            row.UpdatedBy = change.ActorId;
            update = await roles.UpdateAsync(row);
        }
        else if (change.Name is { } name)
        {
            if (row is null)
            {
                row = new ApplicationRole { Name = name, CreatedAt = now, CreatedBy = change.ActorId };
                update = await roles.CreateAsync(row);
            }
            else
            {
                if (row.NormalizedName == AdministratorRole && !string.Equals(row.Name, name, StringComparison.Ordinal))
                {
                    return new(409, Code: "RESERVED_ROLE");
                }

                row.Name = name;
                row.UpdatedAt = now;
                row.UpdatedBy = change.ActorId;
                update = await roles.UpdateAsync(row);
            }
        }
        else
        {
            return new(400, Code: "VALIDATION_FAILED");
        }

        if (!update.Succeeded)
        {
            return IdentityFailure(update);
        }

        if (change.Operation == "role.permissions" && !await HasActiveAdministratorAsync(token))
        {
            return new(409, Code: "LAST_ACTIVE_ADMINISTRATOR");
        }

        if (row.UpdatedAt is not null)
        {
            var affected = db.UserRoles.Where(link => link.RoleId == row.Id).Select(link => link.UserId);
            if (change.Operation == "role.permissions" && await HasIneligibleManagerAsync(affected, token))
            {
                return new(409, Code: "ACTIVE_MANAGER_ASSIGNMENT");
            }

            await db.Users.Where(user => affected.Contains(user.Id)).ExecuteUpdateAsync(
                setters => setters.SetProperty(user => user.PermissionVersion, user => user.PermissionVersion + 1), token);
        }

        var data = Detail(row, desired);
        Audit(db, change, "Role", row.Id, now, before, data);
        return new(change.Id is null ? 201 : 200, data);
    }

    private async Task<bool> CanDelegateAsync(Guid actorId, Guid[] affectedRoles, AdministrationGrant[] desired, CancellationToken token)
    {
        var identityRoles = await db.UserRoles.Where(link => link.UserId == actorId).Select(link => link.RoleId).ToArrayAsync(token);
        if (await db.Roles.AnyAsync(role => identityRoles.Contains(role.Id) && role.NormalizedName == AdministratorRole, token))
        {
            return true;
        }

        if (await db.Roles.AnyAsync(role => affectedRoles.Contains(role.Id) && role.NormalizedName == AdministratorRole, token))
        {
            return false;
        }

        var available = (await GetGrantsAsync(identityRoles, token)).ToHashSet();
        var affected = await GetGrantsAsync(affectedRoles, token);
        return affected.Concat(desired).All(grant => available.Contains(grant));
    }

    private Task<AdministrationGrant[]> GetGrantsAsync(Guid[] roleIds, CancellationToken token) =>
        (from grant in db.RolePermissions
         join permission in db.Permissions on grant.PermissionId equals permission.Id
         where roleIds.Contains(grant.RoleId)
         orderby permission.Key, grant.Scope
         select new AdministrationGrant(permission.Key, grant.Scope)).ToArrayAsync(token);

    private Task<bool> HasActiveAdministratorAsync(CancellationToken token) =>
        (from user in db.Users
         join link in db.UserRoles on user.Id equals link.UserId
         join grant in db.RolePermissions on link.RoleId equals grant.RoleId
         join permission in db.Permissions on grant.PermissionId equals permission.Id
         where user.IsActive && grant.Scope == PermissionScope.All && permission.Key == AdministrationPermissions.Identity
         select user.Id).AnyAsync(token);

    private Task<bool> HasIneligibleManagerAsync(IQueryable<Guid> affected, CancellationToken token)
    {
        var eligible = from link in db.UserRoles
                       join grant in db.RolePermissions on link.RoleId equals grant.RoleId
                       join permission in db.Permissions on grant.PermissionId equals permission.Id
                       where permission.Key == "requisitions.approve" && grant.Scope == PermissionScope.Assigned
                       select link.UserId;
        return db.DepartmentManagers.AnyAsync(manager =>
            affected.Contains(manager.UserId) && !eligible.Contains(manager.UserId), token);
    }

    private AdministrationDetail Detail(ApplicationUser row, IEnumerable<Guid> roleIds) =>
        new(row.Id, row.UserName ?? "", RowVersions.Encode(db, row), Email: row.Email, IsActive: row.IsActive,
            EmployeeId: row.EmployeeId, RoleIds: roleIds.Order().ToArray());

    private AdministrationDetail Detail(ApplicationRole row, AdministrationGrant[] grants) =>
        new(row.Id, row.Name ?? "", RowVersions.Encode(db, row), Grants: grants);

    private static AdministrationResult IdentityFailure(IdentityResult result)
    {
        if (result.Errors.Any(error => error.Code is "DuplicateUserName" or "DuplicateEmail" or "DuplicateRoleName"))
        {
            return new(409, Code: "DUPLICATE_VALUE");
        }

        return result.Errors.Any(error => error.Code == "ConcurrencyFailure")
            ? new(412, Code: "CONCURRENCY_CONFLICT") : new(400, Code: "VALIDATION_FAILED");
    }
}
