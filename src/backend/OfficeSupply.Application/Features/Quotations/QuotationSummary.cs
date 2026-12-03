using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.Quotations;

public sealed record QuotationSummary
{
    public Guid Id { get; init; }
    public required string Number { get; init; }
    public Guid SupplierId { get; init; }
    public required string SupplierCode { get; init; }
    public required string SupplierName { get; init; }
    public QuotationStatus Status { get; init; }
    public DateOnly ValidUntil { get; init; }
    public required string Currency { get; init; }
    public int LineCount { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public required byte[] Version { get; init; }
}
