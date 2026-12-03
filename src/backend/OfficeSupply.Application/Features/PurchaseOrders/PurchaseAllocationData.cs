namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseAllocationData(Guid Id, Guid RequisitionItemId, decimal Quantity, decimal ReceivedQuantity, decimal CancelledQuantity);
