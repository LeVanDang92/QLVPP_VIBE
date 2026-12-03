using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseOrderDraftLine(Guid ProductId, decimal Quantity, Guid? QuotationItemId, Guid? PriceId,
    IReadOnlyList<PurchaseAllocationLine> Allocations);
