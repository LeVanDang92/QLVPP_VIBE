namespace OfficeSupply.Domain.Suppliers;

public sealed record QuotationLine(Guid ProductId, Guid UnitOfMeasureId, decimal Quantity, decimal UnitPrice);
