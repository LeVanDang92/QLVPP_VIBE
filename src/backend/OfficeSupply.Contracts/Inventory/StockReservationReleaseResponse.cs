namespace OfficeSupply.Contracts.Inventory;

public sealed record StockReservationReleaseResponse(Guid Id, Guid RequisitionItemId, Guid WarehouseId, string Quantity,
    string ConsumedQuantity, string ReleasedQuantity, string ActiveHeld, string Version);
