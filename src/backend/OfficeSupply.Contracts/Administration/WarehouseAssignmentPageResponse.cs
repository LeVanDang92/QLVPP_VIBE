namespace OfficeSupply.Contracts.Administration;

public sealed record WarehouseAssignmentPageResponse(WarehouseAssignmentResponse[] Items, int Page, int PageSize, int TotalCount);
