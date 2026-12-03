using System.Data;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Inventory;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class ShortageQueries(OfficeSupplyDbContext db, IPermissionReader permissions) : IShortageQueries
{
    public Task<ShortageResult> ListAsync(Guid actor, ShortageQuery query, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => ListOnceAsync(actor, query, token), token);

    private async Task<ShortageResult> ListOnceAsync(Guid actor, ShortageQuery query, CancellationToken token)
    {
        // Shared locks hold the same view for integrity validation, filtered count and page.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        if (!await CanReadAsync(actor, token))
            return new(403);
        var schema = await RequisitionCancellationBoundary.ReadSchemaAsync(db, token);
        if (schema < RequisitionCancellationBoundary.ReservationSchema)
            return new(409, Code: "DEMAND_COVERAGE_SCHEMA_UNSUPPORTED");

        var reservations = ReservationDemandCoverage.ShortageRows(db);
        var purchases = PurchaseDemandCoverage.Rows(db, schema >= RequisitionCancellationBoundary.PurchaseAllocationSchema);
        var demand = from requisition in db.Set<Requisition>().AsNoTracking()
                     join item in db.Set<RequisitionItem>().AsNoTracking() on requisition.Id equals item.RequisitionId
                     where requisition.Status == RequisitionStatus.Approved &&
                         (!query.CycleId.HasValue || requisition.CycleId == query.CycleId) &&
                         (!query.DepartmentId.HasValue || requisition.DepartmentId == query.DepartmentId) &&
                         (!query.ProductId.HasValue || item.ProductId == query.ProductId) &&
                         (!query.RequisitionId.HasValue || requisition.Id == query.RequisitionId)
                     let reserved = reservations.Where(row => row.RequisitionItemId == item.Id)
                         .Sum(ReservationDemandCoverage.ActiveQuantity)
                     let open = purchases.Where(row => row.DemandId == item.Id && row.Active).Sum(PurchaseDemandCoverage.Outstanding)
                     // A single SUM preserves all three decimal places in SQL Server. Adding
                     // two decimal(38,3) SUM results would reduce the scale to two places.
                     let covered = reservations.Where(row => row.RequisitionItemId == item.Id)
                         .Select(ReservationDemandCoverage.ActiveQuantity)
                         .Concat(purchases.Where(row => row.DemandId == item.Id && row.Active)
                             .Select(PurchaseDemandCoverage.Outstanding)).Sum()
                     select new { requisition, item, reserved, open, covered };

        var invalidReservations = reservations.Where(ReservationDemandCoverage.InvalidCounters);
        if (await demand.AnyAsync(row => row.item.Quantity <= 0m || row.reserved < 0m || row.open < 0m ||
            row.covered > row.item.Quantity || invalidReservations.Any(item => item.RequisitionItemId == row.item.Id) ||
            purchases.Any(purchase => purchase.DemandId == row.item.Id && purchase.Invalid), token))
            return new(409, Code: "DEMAND_COVERAGE_INCONSISTENT");

        var filtered = query.ShortageStatus switch
        {
            "shortage" => demand.Where(row => row.item.Quantity > row.covered),
            "covered" => demand.Where(row => row.item.Quantity == row.covered),
            _ => demand
        };
        var count = await filtered.CountAsync(token);
        var offset = (long)(query.Page - 1) * query.PageSize;
        var result = new List<ShortageLine>();
        if (offset < count)
        {
            var ordered = query.Sort == "-requisitionNumber"
                ? filtered.OrderByDescending(row => row.requisition.Number).ThenBy(row => row.item.Id)
                : filtered.OrderBy(row => row.requisition.Number).ThenBy(row => row.item.Id);
            var projected =
                from row in ordered.Skip((int)offset).Take(query.PageSize)
                join cycle in db.OrderCycles.AsNoTracking() on row.requisition.CycleId equals cycle.Id
                join department in db.Departments.AsNoTracking() on row.requisition.DepartmentId equals department.Id
                join product in db.Products.AsNoTracking() on row.item.ProductId equals product.Id
                join unit in db.UnitsOfMeasure.AsNoTracking() on row.item.UnitOfMeasureId equals unit.Id
                select new
                {
                    DemandId = row.item.Id,
                    RequisitionId = row.requisition.Id,
                    row.requisition.Number,
                    CycleId = cycle.Id,
                    CycleCode = cycle.Code,
                    Department = new ShortageReference(department.Id, department.Code, department.Name),
                    Product = new ShortageReference(product.Id, product.Code, product.Name),
                    Unit = new ShortageReference(unit.Id, unit.Code, unit.Name),
                    DepartmentActive = department.IsActive,
                    ProductActive = product.IsActive,
                    UnitActive = unit.IsActive,
                    UnitChanged = product.UnitOfMeasureId != unit.Id,
                    Requested = row.item.Quantity,
                    Reserved = row.reserved,
                    OpenPurchase = row.open
                };
            var page = await (query.Sort == "-requisitionNumber"
                ? projected.OrderByDescending(row => row.Number).ThenBy(row => row.DemandId)
                : projected.OrderBy(row => row.Number).ThenBy(row => row.DemandId)).ToArrayAsync(token);

            foreach (var row in page)
            {
                var coverage = new DemandCoverage(0m, row.Reserved, row.OpenPurchase);
                if (!coverage.TryGetShortage(row.Requested, out var shortage))
                    return new(409, Code: "DEMAND_COVERAGE_INCONSISTENT");
                result.Add(new(row.DemandId, row.RequisitionId, row.Number, row.CycleId, row.CycleCode,
                    row.Department, row.Product, row.Unit, row.Requested, coverage, shortage,
                    EligibilityIssues(row.DepartmentActive, row.ProductActive, row.UnitActive, row.UnitChanged)));
            }
        }

        await transaction.CommitAsync(token);
        return new(200, new AdministrationPage<ShortageLine>(result, query.Page, query.PageSize, count));
    }

    private static string[] EligibilityIssues(bool departmentActive, bool productActive, bool unitActive, bool unitChanged)
    {
        var issues = new List<string>(4);
        if (!departmentActive) issues.Add("DEPARTMENT_INACTIVE");
        if (!productActive) issues.Add("PRODUCT_INACTIVE");
        if (!unitActive) issues.Add("UNIT_INACTIVE");
        if (unitChanged) issues.Add("BASE_UNIT_CHANGED");
        return issues.ToArray();
    }
}
