using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Inventory;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class PurchaseOrderDraftStore
{
    private static IEnumerable<Guid> DemandIds(PurchaseOrderDraftInput draft) =>
        draft.Items.SelectMany(item => item.Allocations).Select(row => row.RequisitionItemId);

    private static IEnumerable<Guid> DemandIds(PurchaseOrder order) =>
        order.Items.SelectMany(item => item.Allocations).Select(row => row.RequisitionItemId);

    private Task<Guid[]> LocateDemandAsync(Guid orderId, CancellationToken token) =>
        db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT a.RequisitionItemId AS [Value]
            FROM [procurement].[PurchaseOrderItems] i WITH (READCOMMITTEDLOCK, INDEX(IX_PurchaseOrderItems_PurchaseOrderId_ProductId))
            JOIN [procurement].[PurchaseAllocations] a WITH (READCOMMITTEDLOCK) ON a.PurchaseOrderItemId = i.Id
            WHERE i.PurchaseOrderId = {orderId}
            """).ToArrayAsync(token);

    private async Task<Guid[]?> LockDemandRootsAsync(Guid[] ids, CancellationToken token)
    {
        var parents = await db.Set<RequisitionItem>().FromSqlRaw("""
            SELECT * FROM [procurement].[RequisitionItems] WITH (READCOMMITTEDLOCK)
            """).Where(row => ids.Contains(row.Id)).Select(row => row.RequisitionId).Distinct().ToArrayAsync(token);
        foreach (var parent in parents.Order())
            if (!await RequisitionWriteLocks.ById(db, parent).AsNoTracking().AnyAsync(token)) return null;
        return parents;
    }

    private async Task<string?> ValidateDemandAsync(PurchaseOrderDraftInput draft, Guid[] parents, CancellationToken token)
    {
        if (draft.Items.Any(item => item.Allocations.Sum(row => row.Quantity) != item.Quantity))
            return "ALLOCATION_TOTAL_MISMATCH";

        var offers = draft.Items.SelectMany(line => line.Allocations.Select(a => new { line.ProductId, Allocation = a }))
            .GroupBy(row => row.Allocation.RequisitionItemId).ToDictionary(group => group.Key, group => group.ToArray());
        var ids = offers.Keys.ToArray();
        var current = await (
            from row in DemandCoverageRows(ids)
            let item = row.Item
            join requisition in db.Set<Requisition>() on item.RequisitionId equals requisition.Id
            join department in db.Departments on requisition.DepartmentId equals department.Id
            join product in db.Products on item.ProductId equals product.Id
            join unit in db.UnitsOfMeasure on item.UnitOfMeasureId equals unit.Id
            where requisition.Status == RequisitionStatus.Approved && department.IsActive &&
                product.IsActive && unit.IsActive && product.UnitOfMeasureId == item.UnitOfMeasureId
            select row).ToArrayAsync(token);
        if (current.Length != ids.Length || current.Any(row => !parents.Contains(row.Item.RequisitionId))) return "PO_DEMAND_INELIGIBLE";

        foreach (var row in current)
        {
            var proposed = offers[row.Item.Id];
            if (proposed.Any(item => item.ProductId != row.Item.ProductId)) return "PO_DEMAND_INELIGIBLE";
            if (!row.TryGetShortage(out var remaining))
                return "DEMAND_COVERAGE_INCONSISTENT";
            if (proposed.Sum(item => item.Allocation.Quantity) > remaining) return "ALLOCATION_EXCEEDED";
        }
        return null;
    }

    private IQueryable<DemandCoverageRow> DemandCoverageRows(Guid[] ids)
    {
        var reservations = ReservationDemandCoverage.ShortageRows(db);
        var purchases = PurchaseDemandCoverage.Rows(db, true);
        return from item in db.Set<RequisitionItem>().AsNoTracking()
               where ids.Contains(item.Id)
               select new DemandCoverageRow
               {
                   Item = item,
                   Held = reservations.Where(row => row.RequisitionItemId == item.Id).Sum(ReservationDemandCoverage.ActiveQuantity),
                   Open = purchases.Where(row => row.DemandId == item.Id && row.Active).Sum(PurchaseDemandCoverage.Outstanding),
                   Invalid = reservations.Where(ReservationDemandCoverage.InvalidCounters).Any(row => row.RequisitionItemId == item.Id) ||
                       purchases.Any(row => row.DemandId == item.Id && row.Invalid)
               };
    }

    private sealed class DemandCoverageRow
    {
        public required RequisitionItem Item { get; init; }
        public decimal Held { get; init; }
        public decimal Open { get; init; }
        public bool Invalid { get; init; }

        public bool TryGetShortage(out decimal shortage) =>
            new DemandCoverage(0m, Held, Open).TryGetShortage(Item.Quantity, out shortage) && !Invalid;
    }
}
