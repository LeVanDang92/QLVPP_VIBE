namespace OfficeSupply.Application.Features.Quotations;

public sealed record QuotationItemData(Guid Id, Guid ProductId, string ProductCode, string ProductName,
    Guid UnitOfMeasureId, string UnitCode, decimal Quantity, decimal? UnitPrice);
