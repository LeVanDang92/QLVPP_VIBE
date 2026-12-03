namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record ConfirmPurchaseOrder(Guid Actor, string CorrelationId, Guid Id, Guid Key, byte[] Version);
