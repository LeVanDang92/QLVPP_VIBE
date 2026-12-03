using Microsoft.EntityFrameworkCore;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Inventory;

internal static class StockBalanceWriteLocks
{
    internal static Task<StockBalance?> ByKeyAsync(OfficeSupplyDbContext db, Guid warehouseId, Guid productId, CancellationToken token)
    {
        var tracked = db.ChangeTracker.Entries<StockBalance>().SingleOrDefault(entry =>
            entry.Entity.WarehouseId == warehouseId && entry.Entity.ProductId == productId);
        if (tracked is not null)
        {
            if (tracked.State != EntityState.Unchanged)
                throw new InvalidOperationException("The stock key already has pending changes.");

            tracked.State = EntityState.Detached;
        }

        return db.Set<StockBalance>().FromSql($"""
            SELECT * FROM [inventory].[StockBalances] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_StockBalances))
            WHERE [WarehouseId] = {warehouseId} AND [ProductId] = {productId}
            """).AsTracking().SingleOrDefaultAsync(token);
    }
}
