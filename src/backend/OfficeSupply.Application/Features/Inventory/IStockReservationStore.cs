namespace OfficeSupply.Application.Features.Inventory;

public interface IStockReservationStore
{
    Task<StockReservationResult> CreateAsync(CreateStockReservation command, CancellationToken token);
    Task<StockReservationResult> ReleaseAsync(ReleaseStockReservation command, CancellationToken token);
}
