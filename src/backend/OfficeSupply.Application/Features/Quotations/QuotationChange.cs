using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.Quotations;

public sealed record QuotationChange(Guid ActorId, string CorrelationId, Guid? Id, Guid? Key,
    byte[]? Version, QuotationDraft Draft);
