namespace OfficeSupply.Application.Features.Warehouses;

public sealed record WarehouseQuery(int Page, int PageSize, string Sort, string? Search, bool? IsActive,
    Guid? DepartmentId, string? WarehouseKind);
