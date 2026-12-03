namespace OfficeSupply.Application.Features.Administration;

public sealed record AdministrationPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
