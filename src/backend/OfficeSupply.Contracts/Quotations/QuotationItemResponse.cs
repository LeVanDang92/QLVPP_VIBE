using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Quotations;

public sealed record QuotationItemResponse(Guid Id, Guid ProductId, string ProductCode, string ProductName,
    Guid UnitOfMeasureId, string UnitCode, string Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnitPrice);
