using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Procurement;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitRequisitionRequest(string? Reason);
