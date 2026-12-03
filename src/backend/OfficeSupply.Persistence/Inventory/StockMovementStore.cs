using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Inventory;

internal sealed class StockMovementStore(OfficeSupplyDbContext db) : IStockMovementStore
{
    public void Stage(StockMovement movement, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Staging a movement requires the caller's active database transaction.");
        }

        db.Set<StockMovement>().Add(movement);
    }

    public Task<StockMovement?> FindAsync(Guid warehouseId, Guid movementId, CancellationToken cancellationToken) =>
        db.Set<StockMovement>().AsNoTracking().SingleOrDefaultAsync(
            movement => movement.WarehouseId == warehouseId && movement.Id == movementId, cancellationToken);
}
