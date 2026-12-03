namespace OfficeSupply.Contracts.Quotations;

public sealed record QuotationPageResponse(IReadOnlyList<QuotationSummaryResponse> Items, int Page, int PageSize, int TotalCount);
