using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Application.Features.Inventory;

public sealed record StockBalanceQuery(int Page, int PageSize, string Sort, Guid? WarehouseId,
    Guid? DepartmentId, Guid? ProductId, string? Search);

public sealed record StockMovementQuery(int Page, int PageSize, string Sort, Guid? WarehouseId,
    Guid? ProductId, StockMovementType? MovementType, DateTimeOffset? From, DateTimeOffset? To);

public sealed record InventoryOptionQuery(int Page, int PageSize, string Kind, string View, Guid? WarehouseId, string? Search);
