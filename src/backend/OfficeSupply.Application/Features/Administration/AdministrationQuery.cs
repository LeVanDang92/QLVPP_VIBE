namespace OfficeSupply.Application.Features.Administration;

public sealed record AdministrationQuery(int Page, int PageSize, string? Search, bool Descending);
