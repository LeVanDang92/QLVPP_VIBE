namespace OfficeSupply.Application.Features.Inventory;

public interface IStockBalanceReader
{
    // The caller must authorize the requested warehouse before invoking this lookup.
    Task<StockBalanceLookup> FindAsync(Guid warehouseId, Guid productId, CancellationToken cancellationToken);
}
