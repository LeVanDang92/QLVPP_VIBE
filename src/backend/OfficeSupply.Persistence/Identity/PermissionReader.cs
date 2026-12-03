using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Persistence.Identity;

internal sealed class PermissionReader(OfficeSupplyDbContext db) : IPermissionReader
{
    public Task<PermissionScope[]> GetScopesAsync(Guid userId, string permission, CancellationToken cancellationToken)
    {
        return (
            from user in db.Users
            join linked in db.UserRoles on user.Id equals linked.UserId
            join grant in db.RolePermissions on linked.RoleId equals grant.RoleId
            join entry in db.Permissions on grant.PermissionId equals entry.Id
            where user.Id == userId && user.IsActive && !user.MustChangePassword && entry.Key == permission
            select grant.Scope).Distinct().ToArrayAsync(cancellationToken);
    }

    public Task<Guid?> GetActiveDepartmentAsync(Guid userId, CancellationToken cancellationToken)
    {
        return (
            from user in db.Users
            join employee in db.Employees on user.EmployeeId equals (Guid?)employee.Id
            join department in db.Departments on employee.DepartmentId equals department.Id
            where user.Id == userId && user.IsActive && !user.MustChangePassword && employee.IsActive && department.IsActive
            select (Guid?)department.Id).SingleOrDefaultAsync(cancellationToken);
    }
}
