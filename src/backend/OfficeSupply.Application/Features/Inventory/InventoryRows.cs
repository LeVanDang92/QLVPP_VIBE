using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Application.Features.Inventory;

public sealed record InventoryItem(Guid WarehouseId, string WarehouseCode, string WarehouseName, Guid? DepartmentId,
    bool WarehouseActive, Guid ProductId, string ProductCode, string ProductName, bool ProductActive,
    Guid UnitOfMeasureId, string UnitCode, string UnitName);

public sealed record StockBalanceRow(InventoryItem Item, decimal OnHand, decimal Reserved, decimal Available);

public sealed record StockMovementRow(Guid Id, InventoryItem Item, StockMovementType MovementType, decimal QuantityDelta,
    DateTimeOffset OccurredAt, StockMovementSourceType SourceType, Guid? ReversesMovementId);

public sealed record InventoryOption(Guid Id, string Code, string Name);
