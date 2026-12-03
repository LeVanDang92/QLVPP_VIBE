namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseOrderDetail(PurchaseOrderSummary Header, string? Notes, decimal? TotalAmount, IReadOnlyList<PurchaseOrderItemData> Items);
