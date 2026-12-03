namespace OfficeSupply.Domain.Procurement;

public sealed record PurchaseOrderDraft(Guid SupplierId, Guid WarehouseId, string? Currency, DateOnly? ExpectedDate,
    string? Notes, IReadOnlyList<PurchaseOrderLine> Items);
