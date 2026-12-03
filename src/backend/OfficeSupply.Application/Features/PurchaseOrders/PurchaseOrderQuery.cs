using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseOrderQuery(Guid? SupplierId, Guid? WarehouseId, Guid? ProductId, PurchaseOrderStatus? Status,
    DateOnly? From, DateOnly? To, string? Search, int Page, int PageSize);
