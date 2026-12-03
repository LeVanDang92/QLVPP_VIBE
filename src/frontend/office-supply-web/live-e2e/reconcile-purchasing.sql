-- Run against an isolated acceptance fixture inside a consistent read transaction.
SET NOCOUNT ON;
WITH OutstandingPurchase AS (
    SELECT a.RequisitionItemId,
        CONVERT(decimal(28,3), SUM(a.Quantity - a.ReceivedQuantity - a.CancelledQuantity)) AS OpenPurchase
    FROM procurement.PurchaseAllocations a
    JOIN procurement.PurchaseOrderItems i ON i.Id = a.PurchaseOrderItemId
    JOIN procurement.PurchaseOrders p ON p.Id = i.PurchaseOrderId
    WHERE p.OrderedAt IS NOT NULL AND p.Status IN (N'Confirmed', N'PartiallyReceived')
    GROUP BY a.RequisitionItemId
), Reservations AS (
    SELECT RequisitionItemId,
        CONVERT(decimal(28,3), SUM(Quantity - ConsumedQuantity - ReleasedQuantity)) AS ActiveHeld
    FROM inventory.StockReservations
    GROUP BY RequisitionItemId
), Violations AS (
    SELECT 1 AS Violation
    FROM supplier.SupplierProductPrices p
    WHERE p.UnitPrice <= 0 OR (p.EffectiveTo IS NOT NULL AND p.EffectiveTo <= p.EffectiveFrom)
        OR EXISTS (
            SELECT 1 FROM supplier.SupplierProductPrices q
            WHERE q.Id <> p.Id AND q.SupplierId = p.SupplierId AND q.ProductId = p.ProductId
                AND q.Currency = p.Currency
                AND (p.EffectiveTo IS NULL OR q.EffectiveFrom < p.EffectiveTo)
                AND (q.EffectiveTo IS NULL OR p.EffectiveFrom < q.EffectiveTo)
        )
    UNION ALL
    SELECT 1
    FROM procurement.PurchaseAllocations a
    JOIN procurement.PurchaseOrderItems i ON i.Id = a.PurchaseOrderItemId
    JOIN procurement.PurchaseOrders p ON p.Id = i.PurchaseOrderId
    JOIN procurement.RequisitionItems d ON d.Id = a.RequisitionItemId
    JOIN procurement.Requisitions r ON r.Id = d.RequisitionId
    WHERE a.Quantity <= 0 OR a.ReceivedQuantity < 0 OR a.CancelledQuantity < 0
        OR a.ReceivedQuantity + a.CancelledQuantity > a.Quantity OR i.ProductId <> d.ProductId
        OR (p.OrderedAt IS NOT NULL AND r.Status <> N'Approved')
        OR (p.OrderedAt IS NULL AND (a.ReceivedQuantity <> 0 OR a.CancelledQuantity <> 0))
        OR (p.Status = N'Cancelled' AND p.OrderedAt IS NOT NULL
            AND (a.ReceivedQuantity <> 0 OR a.CancelledQuantity <> a.Quantity))
    UNION ALL
    SELECT 1 FROM procurement.PurchaseAllocations
    GROUP BY PurchaseOrderItemId, RequisitionItemId HAVING COUNT_BIG(*) > 1
    UNION ALL
    SELECT 1 FROM procurement.PurchaseOrderItems i
    LEFT JOIN procurement.PurchaseAllocations a ON a.PurchaseOrderItemId = i.Id
    GROUP BY i.Id, i.Quantity HAVING i.Quantity <> COALESCE(SUM(a.Quantity), 0)
    UNION ALL
    -- Fulfilled is zero in Sprint 5. Reconcile the two implemented coverage components.
    SELECT 1
    FROM procurement.RequisitionItems d
    LEFT JOIN OutstandingPurchase p ON p.RequisitionItemId = d.Id
    LEFT JOIN Reservations r ON r.RequisitionItemId = d.Id
    WHERE COALESCE(r.ActiveHeld, 0) < 0 OR COALESCE(p.OpenPurchase, 0) < 0
        OR COALESCE(r.ActiveHeld, 0) + COALESCE(p.OpenPurchase, 0) > d.Quantity
)
SELECT COUNT_BIG(*) FROM Violations;
