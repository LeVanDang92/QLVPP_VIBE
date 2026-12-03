using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Inventory;

public sealed record StockReservationRequest(Guid RequisitionItemId, Guid WarehouseId, [Required] string? Quantity);
