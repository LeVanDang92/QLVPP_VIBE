namespace OfficeSupply.Domain.Procurement;

public sealed record PurchaseOrderLine(Guid ProductId, decimal Quantity, decimal UnitPrice, Guid? QuotationItemId = null,
    Guid? PriceId = null);
