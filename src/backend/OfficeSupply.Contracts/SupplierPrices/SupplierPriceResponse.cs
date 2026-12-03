using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.SupplierPrices;

public sealed record SupplierPriceResponse(Guid Id, Guid SupplierId, Guid ProductId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? QuotationItemId,
    string Currency, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnitPrice,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string Version);
