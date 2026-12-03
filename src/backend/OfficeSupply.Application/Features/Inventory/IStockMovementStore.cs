using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Application.Features.Inventory;

public interface IStockMovementStore
{
    // The posting operation owns the transaction and saves all effects together.
    void Stage(StockMovement movement, CancellationToken cancellationToken);

    // The caller must authorize the warehouse before reading movements.
    Task<StockMovement?> FindAsync(Guid warehouseId, Guid movementId, CancellationToken cancellationToken);
}
