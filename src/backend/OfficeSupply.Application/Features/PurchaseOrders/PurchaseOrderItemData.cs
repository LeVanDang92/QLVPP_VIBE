namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseOrderItemData(Guid Id, Guid ProductId, decimal Quantity, decimal? UnitPrice, decimal? LineAmount,
    Guid? QuotationItemId, Guid? PriceId, IReadOnlyList<PurchaseAllocationData>? Allocations);
