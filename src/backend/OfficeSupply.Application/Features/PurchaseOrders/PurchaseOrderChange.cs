namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseOrderChange(Guid Actor, string CorrelationId, Guid? Id, Guid? Key, byte[]? Version, PurchaseOrderDraftInput Draft);
