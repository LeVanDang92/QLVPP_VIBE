namespace OfficeSupply.Contracts.Inventory;

public sealed record StockReservationResponse(Guid Id, Guid RequisitionItemId, Guid WarehouseId, string Quantity,
    string ActiveHeld, string Version);
