namespace OfficeSupply.Contracts.Quotations;

public record QuotationSummaryResponse(Guid Id, string Number, Guid SupplierId, string SupplierCode,
    string SupplierName, string Status, DateOnly ValidUntil, string Currency,
    int LineCount, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string Version);
