using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.Quotations;

public sealed record QuotationQuery(Guid? SupplierId, QuotationStatus? Status, Guid? ProductId,
    string? Search, DateOnly? From, DateOnly? To, int Page, int PageSize);
