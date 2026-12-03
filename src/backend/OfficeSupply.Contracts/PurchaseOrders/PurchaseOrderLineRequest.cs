using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.PurchaseOrders;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseOrderLineRequest(Guid ProductId, [Required, StringLength(19)] string? Quantity, Guid? QuotationItemId,
    Guid? PriceId, [Required, MaxLength(1000)] PurchaseAllocationRequest?[]? Allocations);
