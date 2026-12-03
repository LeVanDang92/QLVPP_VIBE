-- Execute inside a consistent read transaction against the isolated acceptance fixture.
WITH Ledger AS (
    SELECT WarehouseId, ProductId, SUM(CONVERT(decimal(28,3), QuantityDelta)) AS OnHand
    FROM inventory.StockMovements
    GROUP BY WarehouseId, ProductId
), Held AS (
    SELECT r.WarehouseId, i.ProductId,
        SUM(CONVERT(decimal(28,3), r.Quantity - r.ConsumedQuantity - r.ReleasedQuantity)) AS Reserved
    FROM inventory.StockReservations r
    JOIN procurement.RequisitionItems i ON i.Id = r.RequisitionItemId
    GROUP BY r.WarehouseId, i.ProductId
), StockKeys AS (
    SELECT WarehouseId, ProductId FROM inventory.StockBalances
    UNION SELECT WarehouseId, ProductId FROM Ledger
    UNION SELECT WarehouseId, ProductId FROM Held
), Violations AS (
    SELECT 1 AS Violation
    FROM StockKeys k
    LEFT JOIN inventory.StockBalances b ON b.WarehouseId = k.WarehouseId AND b.ProductId = k.ProductId
    LEFT JOIN Ledger l ON l.WarehouseId = k.WarehouseId AND l.ProductId = k.ProductId
    LEFT JOIN Held h ON h.WarehouseId = k.WarehouseId AND h.ProductId = k.ProductId
    LEFT JOIN inventory.Warehouses w ON w.Id = k.WarehouseId
    LEFT JOIN catalog.Products p ON p.Id = k.ProductId
    WHERE b.WarehouseId IS NULL OR w.Id IS NULL OR p.Id IS NULL
        OR b.OnHand < b.Reserved OR b.Reserved < 0
        OR b.OnHand <> COALESCE(l.OnHand, 0) OR b.Reserved <> COALESCE(h.Reserved, 0)
    UNION ALL
    SELECT 1
    FROM inventory.StockReservations r
    LEFT JOIN procurement.RequisitionItems i ON i.Id = r.RequisitionItemId
    WHERE i.Id IS NULL OR r.Quantity <= 0 OR r.ConsumedQuantity < 0 OR r.ReleasedQuantity < 0
        OR r.ConsumedQuantity + r.ReleasedQuantity > r.Quantity
    UNION ALL
    SELECT 1
    FROM inventory.StockMovements m
    LEFT JOIN inventory.StockMovements original ON original.Id = m.ReversesMovementId
    WHERE (m.ReversesMovementId IS NOT NULL AND original.Id IS NULL) OR m.QuantityDelta = 0
    UNION ALL
    SELECT 1 FROM inventory.StockMovements GROUP BY SourceType, SourceItemId, Leg HAVING COUNT_BIG(*) > 1
    UNION ALL
    SELECT 1 FROM inventory.StockMovements WHERE ReversesMovementId IS NOT NULL
    GROUP BY ReversesMovementId HAVING COUNT_BIG(*) > 1
)
SELECT COUNT_BIG(*) FROM Violations;
