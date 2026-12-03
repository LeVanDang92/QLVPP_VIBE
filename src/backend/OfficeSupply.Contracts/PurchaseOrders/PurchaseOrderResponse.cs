using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.PurchaseOrders;

public sealed record PurchaseOrderResponse(Guid Id, string Number, Guid SupplierId, Guid WarehouseId, string Status, string Currency,
    DateTimeOffset? OrderedAt, DateOnly? ExpectedDate, DateTimeOffset CreatedAt, string Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TotalAmount,
    IReadOnlyList<PurchaseOrderItemResponse> Items)
    : PurchaseOrderSummaryResponse(Id, Number, SupplierId, WarehouseId, Status, Currency, OrderedAt, ExpectedDate, CreatedAt, Version);
