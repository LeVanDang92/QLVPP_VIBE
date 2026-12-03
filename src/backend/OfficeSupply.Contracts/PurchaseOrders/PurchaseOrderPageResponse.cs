namespace OfficeSupply.Contracts.PurchaseOrders;

public sealed record PurchaseOrderPageResponse(IReadOnlyList<PurchaseOrderSummaryResponse> Items, int Page, int PageSize, int TotalCount);
