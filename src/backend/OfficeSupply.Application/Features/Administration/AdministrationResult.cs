namespace OfficeSupply.Application.Features.Administration;

public sealed record AdministrationResult(int Status, AdministrationDetail? Data = null, string? Code = null);
