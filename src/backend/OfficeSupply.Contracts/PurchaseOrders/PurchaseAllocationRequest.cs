using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.PurchaseOrders;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseAllocationRequest(Guid RequisitionItemId, [Required, StringLength(19)] string? Quantity);
