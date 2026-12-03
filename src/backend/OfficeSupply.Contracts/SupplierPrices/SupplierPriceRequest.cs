using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.SupplierPrices;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SupplierPriceRequest(Guid SupplierId, Guid ProductId, string? Currency,
    [Required, StringLength(20)] string? UnitPrice, [Required] DateOnly? EffectiveFrom,
    Guid? QuotationItemId, [Required] string? Reason);
