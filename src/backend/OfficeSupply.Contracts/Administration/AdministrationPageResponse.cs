namespace OfficeSupply.Contracts.Administration;

public sealed record AdministrationPageResponse(
    IReadOnlyList<AdministrationItemResponse> Items, int Page, int PageSize, int TotalCount);
