using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Quotations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record QuotationDraftRequest(Guid SupplierId, [Required] DateOnly? ValidUntil,
    string? Currency, [StringLength(1000)] string? Notes,
    [Required] QuotationLineRequest?[]? Items);
