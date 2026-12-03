using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Quotations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record QuotationLineRequest(Guid ProductId, [Required, StringLength(19)] string? Quantity,
    [Required, StringLength(20)] string? UnitPrice);
