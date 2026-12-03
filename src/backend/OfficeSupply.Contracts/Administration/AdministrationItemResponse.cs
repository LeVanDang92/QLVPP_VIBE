namespace OfficeSupply.Contracts.Administration;

public sealed record AdministrationItemResponse(Guid Id, string Name, string? Code, string? Details, bool? IsActive);
