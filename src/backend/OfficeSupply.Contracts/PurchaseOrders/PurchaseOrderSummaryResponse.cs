namespace OfficeSupply.Contracts.PurchaseOrders;

public record PurchaseOrderSummaryResponse(Guid Id, string Number, Guid SupplierId, Guid WarehouseId, string Status, string Currency,
    DateTimeOffset? OrderedAt, DateOnly? ExpectedDate, DateTimeOffset CreatedAt, string Version);
