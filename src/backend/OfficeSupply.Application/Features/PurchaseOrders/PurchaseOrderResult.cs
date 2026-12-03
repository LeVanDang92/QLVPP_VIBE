using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseOrderResult(int Status, string? Code = null, PurchaseOrderDetail? Detail = null,
    AdministrationPage<PurchaseOrderSummary>? Page = null);
