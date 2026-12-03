using System.Text.Json.Serialization;

namespace OfficeSupply.Contracts.Quotations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record QuotationActionRequest(string? Reason);
