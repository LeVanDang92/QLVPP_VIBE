using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseOrderSummary(Guid Id, string Number, Guid SupplierId, Guid WarehouseId, PurchaseOrderStatus Status,
    string Currency, DateTimeOffset? OrderedAt, DateOnly? ExpectedDate, DateTimeOffset CreatedAt, string Version);
