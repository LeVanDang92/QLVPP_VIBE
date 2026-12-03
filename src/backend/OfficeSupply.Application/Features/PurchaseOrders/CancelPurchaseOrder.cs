namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record CancelPurchaseOrder(Guid Actor, string CorrelationId, Guid Id, Guid Key, byte[] Version, string Reason);
