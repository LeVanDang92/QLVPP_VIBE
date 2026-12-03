using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record PurchaseOrderDraftInput(Guid SupplierId, Guid WarehouseId, string? Currency, DateOnly? ExpectedDate,
    string? Notes, IReadOnlyList<PurchaseOrderDraftLine> Items)
{
    public PurchaseOrderDraftInput? Normalize()
    {
        var currency = Currency?.Trim().ToUpperInvariant() ?? PurchaseOrderMoney.Currency;
        var notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
        if (SupplierId == Guid.Empty || WarehouseId == Guid.Empty || currency != PurchaseOrderMoney.Currency ||
            notes?.Length > 1000 || Items.Count is < 1 or > 200 ||
            Items.Select(row => row.ProductId).Distinct().Count() != Items.Count ||
            Items.Sum(row => row.Allocations.Count) > 1000 || Items.Any(row =>
                row.ProductId == Guid.Empty || row.QuotationItemId == Guid.Empty || row.PriceId == Guid.Empty ||
                !RequisitionQuantity.IsValid(row.Quantity) || row.Allocations.Count == 0 ||
                row.Allocations.Any(a => a.RequisitionItemId == Guid.Empty || !RequisitionQuantity.IsValid(a.Quantity)) ||
                row.Allocations.Select(a => a.RequisitionItemId).Distinct().Count() != row.Allocations.Count))
            return null;

        return this with
        {
            Currency = currency,
            Notes = notes,
            Items = Items.OrderBy(row => row.ProductId).Select(row => row with
            {
                Allocations = row.Allocations.OrderBy(a => a.RequisitionItemId).ToArray()
            }).ToArray()
        };
    }
}
