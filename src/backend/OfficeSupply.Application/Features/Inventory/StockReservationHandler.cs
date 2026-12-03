using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.Inventory;

public sealed class StockReservationHandler(IStockReservationStore store)
{
    public Task<StockReservationResult> CreateAsync(Guid actor, string correlationId, Guid key,
        Guid requisitionItemId, Guid warehouseId, string? quantity, CancellationToken token)
    {
        if (key == Guid.Empty || requisitionItemId == Guid.Empty || warehouseId == Guid.Empty ||
            !RequisitionQuantity.TryParse(quantity, out var amount))
        {
            return Task.FromResult(new StockReservationResult(400, Code: "VALIDATION_FAILED"));
        }

        return store.CreateAsync(new(actor, correlationId, key, requisitionItemId, warehouseId, amount), token);
    }

    public Task<StockReservationResult> ReleaseAsync(Guid actor, string correlationId, Guid key,
        Guid reservationId, byte[] version, string? reason, CancellationToken token)
    {
        var cleaned = reason?.Trim();
        if (key == Guid.Empty || reservationId == Guid.Empty || version.Length != 8 || cleaned is not { Length: > 0 and <= 1000 })
            return Task.FromResult(new StockReservationResult(400, Code: "VALIDATION_FAILED"));

        return store.ReleaseAsync(new(actor, correlationId, key, reservationId, version, cleaned), token);
    }
}
