namespace OfficeSupply.Application.Features.Quotations;

public sealed record QuotationData(QuotationSummary Header, string? Notes, IReadOnlyList<QuotationItemData> Items);
