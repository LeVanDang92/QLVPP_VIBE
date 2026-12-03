namespace OfficeSupply.Application.Features.Inventory;

public sealed record CreateStockReservation(Guid Actor, string CorrelationId, Guid Key,
    Guid RequisitionItemId, Guid WarehouseId, decimal Quantity);
