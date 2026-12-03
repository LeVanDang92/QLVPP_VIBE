using System.Data;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Persistence.Identity;

internal sealed class AdministrationQueries(OfficeSupplyDbContext db, IPermissionReader permissions, IdentityAdministration identity) : IAdministrationQueries
{
    public Task<AdministrationPage<AdministrationItem>> GetUsersAsync(AdministrationQuery query, CancellationToken token) =>
        ReadAsync(db.Users.AsNoTracking()
            .Where(user => query.Search == null || (user.UserName != null && user.UserName.Contains(query.Search)) ||
                (user.Email != null && user.Email.Contains(query.Search))).Select(user =>
            new AdministrationItem { Id = user.Id, Name = user.UserName ?? "", Details = user.Email, IsActive = user.IsActive }),
            query, token);

    public Task<AdministrationPage<AdministrationItem>> GetRolesAsync(AdministrationQuery query, CancellationToken token) =>
        ReadAsync(db.Roles.AsNoTracking()
            .Where(role => query.Search == null || (role.Name != null && role.Name.Contains(query.Search))).Select(role =>
            new AdministrationItem { Id = role.Id, Name = role.Name ?? "" }), query, token);

    public Task<AdministrationPage<AdministrationItem>> GetPermissionsAsync(AdministrationQuery query, CancellationToken token) =>
        ReadAsync(db.Permissions.AsNoTracking()
            .Where(permission => query.Search == null || permission.Key.Contains(query.Search) ||
                permission.Description.Contains(query.Search)).Select(permission =>
            new AdministrationItem { Id = permission.Id, Name = permission.Key, Details = permission.Description }),
            query, token);

    public async Task<(int Status, AdministrationPage<WarehouseAssignmentData>? Page)> GetWarehouseOptionsAsync(Guid actor, Guid target,
        AdministrationQuery query, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var scopes = await permissions.GetScopesAsync(actor, AdministrationPermissions.Identity, token);
        if (!scopes.Contains(PermissionScope.All))
        {
            return (403, null);
        }

        var status = await identity.CheckWarehouseTargetAsync(actor, target, token);
        if (status != 200)
        {
            return (status, null);
        }

        if (!await db.Users.AnyAsync(user => user.Id == target && user.IsActive, token))
        {
            return (200, new([], query.Page, query.PageSize, 0));
        }

        var options = WarehouseAssignmentQueries.WithMetadata(db, db.Warehouses.AsNoTracking()
            .Where(warehouse => warehouse.IsActive &&
                (query.Search == null || warehouse.Code.Contains(query.Search) || warehouse.Name.Contains(query.Search))));
        var count = await options.CountAsync(token);
        var ordered = query.Descending ? options.OrderByDescending(warehouse => warehouse.WarehouseName) :
            options.OrderBy(warehouse => warehouse.WarehouseName);
        var page = await ordered.ThenBy(warehouse => warehouse.WarehouseId).Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize).ToArrayAsync(token);
        return (200, new(page, query.Page, query.PageSize, count));
    }

    public Task<AdministrationPage<AdministrationItem>> GetDepartmentsAsync(
        AdministrationQuery query, OrganizationAccess access, CancellationToken token) =>
        ReadAsync(db.Departments.AsNoTracking()
            .Where(department => access.AllDepartments || department.Id == access.DepartmentId)
            .Where(department => query.Search == null || department.Name.Contains(query.Search) ||
                department.Code.Contains(query.Search))
            .Select(department => new AdministrationItem
            {
                Id = department.Id,
                Name = department.Name,
                Code = department.Code,
                IsActive = department.IsActive
            }),
            query, token);

    public Task<AdministrationPage<AdministrationItem>> GetEmployeesAsync(
        AdministrationQuery query, OrganizationAccess access, CancellationToken token) =>
        ReadAsync(db.Employees.AsNoTracking()
            .Where(employee => access.AllDepartments || employee.DepartmentId == access.DepartmentId)
            .Where(employee => query.Search == null || employee.Name.Contains(query.Search) ||
                employee.Code.Contains(query.Search) || employee.Email.Contains(query.Search))
            .Select(employee => new AdministrationItem
            {
                Id = employee.Id,
                Name = employee.Name,
                Code = employee.Code,
                Details = employee.Email,
                IsActive = employee.IsActive
            }),
            query, token);

    public async Task<DepartmentManagers?> GetDepartmentManagersAsync(Guid id, OrganizationAccess access, CancellationToken token)
    {
        var data = await db.Departments.AsNoTracking()
            .Where(department => department.Id == id && (access.AllDepartments || department.Id == access.DepartmentId))
            .Select(department => new
            {
                Version = EF.Property<byte[]>(department, "RowVersion"),
                Managers = db.DepartmentManagers.Where(manager => manager.DepartmentId == department.Id)
                    .OrderBy(manager => manager.UserId).Select(manager => manager.UserId).ToArray()
            })
            .SingleOrDefaultAsync(token);
        return data is null ? null : new DepartmentManagers(id, data.Managers, data.Version);
    }

    public Task<AdministrationPage<AdministrationItem>> GetManagerCandidatesAsync(Guid id, OrganizationAccess access,
        AdministrationQuery query, CancellationToken token)
    {
        var options =
            from user in db.Users
            join employee in db.Employees on user.EmployeeId equals (Guid?)employee.Id
            join department in db.Departments on employee.DepartmentId equals department.Id
            where department.Id == id && (access.AllDepartments || department.Id == access.DepartmentId) &&
                department.IsActive && employee.IsActive && user.IsActive &&
                (query.Search == null || employee.Name.Contains(query.Search) || employee.Code.Contains(query.Search)) &&
                (from link in db.UserRoles
                 join grant in db.RolePermissions on link.RoleId equals grant.RoleId
                 join permission in db.Permissions on grant.PermissionId equals permission.Id
                 where link.UserId == user.Id && permission.Key == "requisitions.approve" && grant.Scope == PermissionScope.Assigned
                 select grant.RoleId).Any()
            select new AdministrationItem { Id = user.Id, Name = employee.Name, Code = employee.Code };
        return ReadAsync(options, query, token);
    }

    private static async Task<AdministrationPage<AdministrationItem>> ReadAsync(
        IQueryable<AdministrationItem> rows, AdministrationQuery query, CancellationToken token)
    {
        var ordered = query.Descending ? rows.OrderByDescending(row => row.Name) : rows.OrderBy(row => row.Name);
        var count = await rows.CountAsync(token);
        var page = await ordered.ThenBy(row => row.Id).Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize).ToListAsync(token);
        return new AdministrationPage<AdministrationItem>(page, query.Page, query.PageSize, count);
    }
}
