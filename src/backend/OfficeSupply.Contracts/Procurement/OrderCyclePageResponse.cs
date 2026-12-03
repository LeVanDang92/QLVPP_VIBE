namespace OfficeSupply.Contracts.Procurement;

public sealed record OrderCyclePageResponse(IReadOnlyList<OrderCycleResponse> Items, int Page, int PageSize, int TotalCount);
