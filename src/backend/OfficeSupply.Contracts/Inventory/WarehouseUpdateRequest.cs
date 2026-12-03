using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Inventory;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WarehouseUpdateRequest([Required, StringLength(50)] string Code, [Required, StringLength(200)] string Name);
