using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Procurement;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideRequisitionRequest(string? Reason);
