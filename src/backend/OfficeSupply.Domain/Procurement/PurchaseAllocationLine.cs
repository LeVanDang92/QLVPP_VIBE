namespace OfficeSupply.Domain.Procurement;

public sealed record PurchaseAllocationLine(Guid RequisitionItemId, decimal Quantity);
