namespace OfficeSupply.Contracts.Quotations;

public sealed record QuotationResponse(Guid Id, string Number, Guid SupplierId, string SupplierCode,
    string SupplierName, string Status, DateOnly ValidUntil, string Currency, int LineCount,
    DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string Version, string? Notes,
    IReadOnlyList<QuotationItemResponse> Items) : QuotationSummaryResponse(Id, Number, SupplierId,
        SupplierCode, SupplierName, Status, ValidUntil, Currency, LineCount, CreatedAt, UpdatedAt, Version);
