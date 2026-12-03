namespace OfficeSupply.Application.Features.Inventory;

public sealed record StockReservationData(Guid Id, Guid RequisitionItemId, Guid WarehouseId, decimal Quantity,
    decimal ActiveHeld, string Version, decimal ConsumedQuantity = 0m, decimal ReleasedQuantity = 0m);
