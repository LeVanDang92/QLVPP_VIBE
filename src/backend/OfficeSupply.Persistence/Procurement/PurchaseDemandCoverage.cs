using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Procurement;

internal static class PurchaseDemandCoverage
{
    internal static readonly Expression<Func<PurchaseCoverageRow, decimal>> Outstanding =
        row => row.Quantity - row.Received - row.Cancelled;

    internal static IQueryable<PurchaseCoverageRow> Rows(OfficeSupplyDbContext db, bool enabled)
    {
        if (!enabled)
            return db.Database.SqlQueryRaw<int>("SELECT 0 AS [Value] WHERE 1=0").Select(_ => new PurchaseCoverageRow
            {
                DemandId = Guid.Empty,
                Quantity = 0m,
                Received = 0m,
                Cancelled = 0m,
                Active = false,
                Invalid = false
            });

        return from allocation in db.Set<PurchaseAllocation>().FromSqlRaw("""
                   SELECT a.* FROM [procurement].[PurchaseAllocations] AS a
                   WITH (FORCESEEK (IX_PurchaseAllocations_RequisitionItemId_PurchaseOrderItemId (RequisitionItemId)))
                   """).AsNoTracking()
               join item in db.Set<PurchaseOrderItem>().AsNoTracking() on allocation.PurchaseOrderItemId equals item.Id
               join order in db.Set<PurchaseOrder>().AsNoTracking() on item.PurchaseOrderId equals order.Id
               select new PurchaseCoverageRow
               {
                   DemandId = allocation.RequisitionItemId,
                   Quantity = allocation.Quantity,
                   Received = allocation.ReceivedQuantity,
                   Cancelled = allocation.CancelledQuantity,
                   Active = order.OrderedAt != null &&
                       (order.Status == PurchaseOrderStatus.Confirmed || order.Status == PurchaseOrderStatus.PartiallyReceived),
                   Invalid = allocation.Quantity <= 0m || allocation.ReceivedQuantity < 0m ||
                       allocation.CancelledQuantity < 0m || allocation.ReceivedQuantity + allocation.CancelledQuantity > allocation.Quantity ||
                       (order.Status == PurchaseOrderStatus.Draft &&
                           (order.OrderedAt != null || allocation.ReceivedQuantity != 0m || allocation.CancelledQuantity != 0m)) ||
                       (order.Status != PurchaseOrderStatus.Draft && order.Status != PurchaseOrderStatus.Cancelled && order.OrderedAt == null) ||
                       ((order.Status == PurchaseOrderStatus.Received || order.Status == PurchaseOrderStatus.Closed) &&
                           allocation.ReceivedQuantity + allocation.CancelledQuantity != allocation.Quantity)
               };
    }

    internal sealed class PurchaseCoverageRow
    {
        public Guid DemandId { get; init; }
        public decimal Quantity { get; init; }
        public decimal Received { get; init; }
        public decimal Cancelled { get; init; }
        public bool Active { get; init; }
        public bool Invalid { get; init; }
    }
}
