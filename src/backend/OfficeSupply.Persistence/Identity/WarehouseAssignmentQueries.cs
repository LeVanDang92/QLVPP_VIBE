using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Identity;

internal static class WarehouseAssignmentQueries
{
    internal static IQueryable<WarehouseAssignmentData> WithMetadata(OfficeSupplyDbContext db, IQueryable<Warehouse> warehouses) =>
        from warehouse in warehouses
        join department in db.Departments.AsNoTracking() on warehouse.DepartmentId equals (Guid?)department.Id into departments
        from department in departments.DefaultIfEmpty()
        select new WarehouseAssignmentData
        {
            WarehouseId = warehouse.Id,
            WarehouseCode = warehouse.Code,
            WarehouseName = warehouse.Name,
            DepartmentId = warehouse.DepartmentId,
            DepartmentName = department == null ? null : department.Name,
            IsActive = warehouse.IsActive
        };

    internal static Task<WarehouseAssignmentData[]> ReadAsync(OfficeSupplyDbContext db, Guid target, CancellationToken token) =>
        WithMetadata(db, db.Warehouses.AsNoTracking().Where(warehouse => db.UserWarehouseAssignments
            .Any(assignment => assignment.UserId == target && assignment.WarehouseId == warehouse.Id)))
        .OrderBy(warehouse => warehouse.WarehouseCode).ThenBy(warehouse => warehouse.WarehouseId).ToArrayAsync(token);
}
