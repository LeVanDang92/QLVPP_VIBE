namespace OfficeSupply.Application.Features.Warehouses;

public sealed record WarehouseResult(int Status, WarehouseData? Data = null, string? Code = null);
