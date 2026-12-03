using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Organization;
using static OfficeSupply.Persistence.Identity.AdministrationWriter;

namespace OfficeSupply.Persistence.Identity;

internal sealed class OrganizationAdministration(OfficeSupplyDbContext db)
{
    internal async Task<AdministrationResult?> CheckAccessAsync(
        AdministrationChange change, bool all, Guid? ownDepartment, CancellationToken token)
    {
        var isDepartment = change.Operation.StartsWith("department.", StringComparison.Ordinal);
        if (isDepartment && change.Id is null)
        {
            return all ? null : new(403);
        }

        if (!all && ownDepartment is null)
        {
            return new(404);
        }

        if (change.Id is { } id)
        {
            var accessible = isDepartment
                ? await db.Departments.AnyAsync(row => row.Id == id && (all || row.Id == ownDepartment), token)
                : await db.Employees.AnyAsync(row => row.Id == id && (all || row.DepartmentId == ownDepartment), token);
            if (!accessible)
            {
                return new(404);
            }
        }

        if (change.DepartmentId is { } departmentId && !await db.Departments.AnyAsync(
                row => row.Id == departmentId && (all || row.Id == ownDepartment), token))
        {
            return new(404);
        }

        return null;
    }

    internal Task<AdministrationResult> ExecuteAsync(AdministrationChange change, DateTimeOffset now, CancellationToken token) =>
        change.Operation.StartsWith("department.", StringComparison.Ordinal)
            ? DepartmentAsync(change, now, token)
            : EmployeeAsync(change, now, token);

    private async Task<AdministrationResult> DepartmentAsync(AdministrationChange change, DateTimeOffset now, CancellationToken token)
    {
        var row = change.Id is { } id ? await db.Departments.SingleOrDefaultAsync(item => item.Id == id, token) : null;
        if (change.Id is not null && row is null)
        {
            return new(404);
        }

        if (change.Operation == "department.detail" && row is not null)
        {
            return new(200, Detail(row));
        }

        if (row is not null && !RowVersions.Matches(db, row, change.Version))
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }

        var before = row is null ? null : Detail(row);
        if (change.Operation == "department.deactivate" && row is not null)
        {
            if (await db.Employees.AnyAsync(employee => employee.DepartmentId == row.Id && employee.IsActive, token) ||
                await db.DepartmentManagers.AnyAsync(manager => manager.DepartmentId == row.Id, token))
            {
                return new(409, Code: "ACTIVE_DEPARTMENT_REFERENCES");
            }

            row.Deactivate(now, change.ActorId);
        }
        else if (change.Code is { } code && change.Name is { } name)
        {
            try
            {
                if (row is null)
                {
                    row = new Department(code, name, now, change.ActorId);
                    db.Departments.Add(row);
                }
                else
                {
                    row.Edit(code, name, now, change.ActorId);
                }
            }
            catch (ArgumentException)
            {
                return new(400, Code: "VALIDATION_FAILED");
            }
        }
        else
        {
            return new(400, Code: "VALIDATION_FAILED");
        }

        Audit(db, change, "Department", row.Id, now, before, new { row.Code, row.Name, row.IsActive });
        await db.SaveChangesAsync(token);
        return new(change.Id is null ? 201 : 200, Detail(row));
    }

    private async Task<AdministrationResult> EmployeeAsync(AdministrationChange change, DateTimeOffset now, CancellationToken token)
    {
        var row = change.Id is { } id ? await db.Employees.SingleOrDefaultAsync(item => item.Id == id, token) : null;
        if (change.Id is not null && row is null)
        {
            return new(404);
        }

        if (change.Operation == "employee.detail" && row is not null)
        {
            return new(200, Detail(row));
        }

        if (row is not null && !RowVersions.Matches(db, row, change.Version))
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }

        var before = row is null ? null : Detail(row);
        var deactivating = change.Operation == "employee.deactivate";
        var linked = row is null ? null : await db.Users.SingleOrDefaultAsync(user => user.EmployeeId == row.Id, token);
        if (row is not null && linked is not null && (deactivating || row.DepartmentId != change.DepartmentId) &&
            await db.DepartmentManagers.AnyAsync(manager => manager.UserId == linked.Id, token))
        {
            return new(409, Code: "ACTIVE_MANAGER_ASSIGNMENT");
        }

        if (deactivating && row is not null)
        {
            row.Deactivate(now, change.ActorId);
        }
        else if (change.Code is { } code && change.Name is { } name && change.Email is { } email &&
            change.DepartmentId is { } departmentId)
        {
            var department = await db.Departments.SingleOrDefaultAsync(item => item.Id == departmentId, token);
            if (department is null || !department.IsActive)
            {
                return new(400, Code: "INVALID_DEPARTMENT");
            }

            try
            {
                if (row is null)
                {
                    row = new Employee(code, name, email, department, now, change.ActorId);
                    db.Employees.Add(row);
                }
                else
                {
                    row.Edit(code, name, email, department, now, change.ActorId);
                }
            }
            catch (ArgumentException)
            {
                return new(400, Code: "VALIDATION_FAILED");
            }
        }
        else
        {
            return new(400, Code: "VALIDATION_FAILED");
        }

        if (linked is not null && before is not null &&
            (before.DepartmentId != row.DepartmentId || before.IsActive != row.IsActive))
        {
            linked.PermissionVersion++;
        }

        Audit(db, change, "Employee", row.Id, now, before, new { row.Code, row.Name, row.Email, row.DepartmentId, row.IsActive });
        await db.SaveChangesAsync(token);
        return new(change.Id is null ? 201 : 200, Detail(row));
    }

    private AdministrationDetail Detail(Department row) =>
        new(row.Id, row.Name, RowVersions.Encode(db, row), row.Code, IsActive: row.IsActive);

    private AdministrationDetail Detail(Employee row) =>
        new(row.Id, row.Name, RowVersions.Encode(db, row), row.Code, row.Email, row.IsActive, row.DepartmentId);
}
