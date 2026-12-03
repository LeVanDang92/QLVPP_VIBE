namespace OfficeSupply.Contracts.Inventory;

public sealed record WarehousePageResponse(WarehouseResponse[] Items, int Page, int PageSize, int TotalCount);
