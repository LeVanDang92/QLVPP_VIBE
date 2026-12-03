namespace OfficeSupply.Contracts.Procurement;

public sealed record RequisitionPageResponse(IReadOnlyList<RequisitionSummaryResponse> Items, int Page, int PageSize, int TotalCount);
