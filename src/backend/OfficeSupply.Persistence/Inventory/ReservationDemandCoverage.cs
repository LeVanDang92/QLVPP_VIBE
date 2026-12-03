using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Inventory;

internal static class ReservationDemandCoverage
{
    internal static readonly Expression<Func<StockReservation, decimal>> ActiveQuantity =
        row => row.Quantity - row.ConsumedQuantity - row.ReleasedQuantity;

    internal static readonly Expression<Func<StockReservation, bool>> InvalidCounters =
        row => row.Quantity <= 0m || row.ConsumedQuantity < 0m || row.ReleasedQuantity < 0m ||
            row.ConsumedQuantity + row.ReleasedQuantity > row.Quantity;

    // Correlated shortage reads always identify a demand line. Seek its range while keeping
    // the transaction's shared Serializable locks.
    internal static IQueryable<StockReservation> ShortageRows(OfficeSupplyDbContext db) =>
        db.Set<StockReservation>().FromSqlRaw("""
            SELECT r.* FROM [inventory].[StockReservations] AS r
            WITH (FORCESEEK (IX_StockReservations_RequisitionItemId_WarehouseId (RequisitionItemId)))
            """).AsNoTracking();

    internal static IQueryable<StockReservation> LockedDemandRows(OfficeSupplyDbContext db, Guid itemId) =>
        db.Set<StockReservation>().FromSql($"""
            SELECT r.* FROM [inventory].[StockReservations] AS r
            WITH (READCOMMITTEDLOCK, FORCESEEK (IX_StockReservations_RequisitionItemId_WarehouseId (RequisitionItemId)))
            WHERE r.RequisitionItemId={itemId}
            """).AsNoTracking();
}
