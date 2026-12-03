using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.Suppliers;

public sealed record SupplierChange(Guid Actor, string CorrelationId, Guid? Id = null, SupplierValues? Values = null,
    byte[]? Version = null, Guid? Key = null);
