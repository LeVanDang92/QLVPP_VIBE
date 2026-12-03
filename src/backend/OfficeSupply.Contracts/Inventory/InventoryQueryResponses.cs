namespace OfficeSupply.Contracts.Inventory;

public sealed record InventoryPageResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record InventoryItemResponse(Guid WarehouseId, string WarehouseCode, string WarehouseName, Guid? DepartmentId,
    bool WarehouseActive, Guid ProductId, string ProductCode, string ProductName, bool ProductActive,
    Guid UnitOfMeasureId, string UnitCode, string UnitName);

public sealed record StockBalanceResponse(InventoryItemResponse Item, string OnHand, string Reserved, string Available);

public sealed record StockMovementResponse(Guid Id, InventoryItemResponse Item, string MovementType, string QuantityDelta,
    DateTimeOffset OccurredAt, string SourceType, Guid? ReversesMovementId);

public sealed record InventoryOptionResponse(Guid Id, string Code, string Name);
