using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Application.Features.Inventory;

public interface IInventoryTransaction
{
    // The authorized owner supplies the complete batch with trusted occurrence times.
    // The owner saves and commits all effects, or rolls back on any failure.
    Task StageAsync(IReadOnlyCollection<StockMovement> movements, CancellationToken cancellationToken);
}
