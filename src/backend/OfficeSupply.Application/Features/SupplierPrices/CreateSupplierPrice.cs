namespace OfficeSupply.Application.Features.SupplierPrices;

public sealed record CreateSupplierPrice(Guid ActorId, string CorrelationId, Guid IdempotencyKey,
    Guid SupplierId, Guid ProductId, string? Currency, decimal UnitPrice, DateOnly EffectiveFrom,
    Guid? QuotationItemId, string? Reason);
