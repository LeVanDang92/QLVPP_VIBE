using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Inventory;

internal sealed class StockBalanceReader(OfficeSupplyDbContext db) : IStockBalanceReader
{
    public async Task<StockBalanceLookup> FindAsync(Guid warehouseId, Guid productId, CancellationToken cancellationToken)
    {
        var result = await (
            from warehouse in db.Warehouses.AsNoTracking()
            where warehouse.Id == warehouseId
            from product in db.Products.AsNoTracking()
            where product.Id == productId
            join stock in db.Set<StockBalance>().AsNoTracking()
                on new { WarehouseId = warehouse.Id, ProductId = product.Id }
                equals new { stock.WarehouseId, stock.ProductId } into balances
            from balance in balances.DefaultIfEmpty()
            select new StockBalanceLookup(true, balance)
        ).SingleOrDefaultAsync(cancellationToken);

        return result ?? new StockBalanceLookup(false, null);
    }
}
