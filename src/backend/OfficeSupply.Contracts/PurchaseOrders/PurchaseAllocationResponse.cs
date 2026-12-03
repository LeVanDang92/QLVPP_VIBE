namespace OfficeSupply.Contracts.PurchaseOrders;

public sealed record PurchaseAllocationResponse(Guid Id, Guid RequisitionItemId, string Quantity, string ReceivedQuantity, string CancelledQuantity);
