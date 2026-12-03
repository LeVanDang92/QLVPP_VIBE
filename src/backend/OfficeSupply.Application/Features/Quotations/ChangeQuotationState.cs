using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.Quotations;

public sealed record ChangeQuotationState(Guid ActorId, string CorrelationId, Guid Id, Guid Key,
    byte[] Version, QuotationAction Action, string? Reason);
