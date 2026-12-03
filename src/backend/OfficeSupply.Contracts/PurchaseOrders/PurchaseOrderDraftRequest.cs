using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.PurchaseOrders;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseOrderDraftRequest(Guid SupplierId, Guid WarehouseId, string? Currency, DateOnly? ExpectedDate,
    string? Notes, [Required, MaxLength(200)] PurchaseOrderLineRequest?[]? Items);
