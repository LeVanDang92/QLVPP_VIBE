namespace OfficeSupply.Application.Features.Quotations;

public sealed record QuotationResult(int Status, QuotationData? Data = null, string? Code = null);
