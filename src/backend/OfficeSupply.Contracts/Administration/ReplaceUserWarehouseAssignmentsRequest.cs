using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Administration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReplaceUserWarehouseAssignmentsRequest([Required] Guid[] WarehouseIds);
