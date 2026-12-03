using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Procurement;

internal static class RequisitionCancellationBoundary
{
    internal const int ReservationSchema = 21;
    internal const int PurchaseAllocationSchema = 25;

    // Both callers hold the Requisition update lock before reading or writing a dependency.
    internal static async Task<bool> CanCancelAsync(OfficeSupplyDbContext db, Guid requisitionId, CancellationToken token)
    {
        var schema = await ReadSchemaAsync(db, token);
        if (schema < ReservationSchema)
        {
            return schema > 0;
        }

        try
        {
            if (await (
                from item in db.Set<RequisitionItem>()
                join reservation in db.Set<StockReservation>() on item.Id equals reservation.RequisitionItemId
                where item.RequisitionId == requisitionId
                select reservation.Id).AnyAsync(token)) return false;
            return schema < PurchaseAllocationSchema || !await ActivatedAllocations(db).AnyAsync(allocation => db.Set<RequisitionItem>()
                .Any(item => item.Id == allocation.RequisitionItemId && item.RequisitionId == requisitionId), token);
        }
        catch (SqlException error) when (error.Number is 208 or 229 or 297)
        {
            return false;
        }
    }

    internal static async Task<bool> SupportsReservationsAsync(OfficeSupplyDbContext db, CancellationToken token)
        => await ReadSchemaAsync(db, token) >= ReservationSchema;

    internal static async Task<bool> SupportsDraftPurchasingAsync(OfficeSupplyDbContext db, CancellationToken token) =>
        await ReadSchemaAsync(db, token) >= PurchaseAllocationSchema;

    private static IQueryable<PurchaseAllocation> ActivatedAllocations(OfficeSupplyDbContext db) =>
        from allocation in db.Set<PurchaseAllocation>()
        join item in db.Set<PurchaseOrderItem>() on allocation.PurchaseOrderItemId equals item.Id
        join order in db.Set<PurchaseOrder>() on item.PurchaseOrderId equals order.Id
        where (order.Status != PurchaseOrderStatus.Draft && order.Status != PurchaseOrderStatus.Cancelled) || order.OrderedAt != null ||
              allocation.ReceivedQuantity != 0 || allocation.CancelledQuantity != 0
        select allocation;

    internal static async Task<int> ReadSchemaAsync(OfficeSupplyDbContext db, CancellationToken token)
    {
        try
        {
            return await db.Database.SqlQueryRaw<int>("""
                SELECT COALESCE(MAX(known.MigrationCount), 0) AS [Value]
                FROM (VALUES
                    (18, N'20261128042321_AddRequisitionSubmissionHistory'),
                    (19, N'20261201011518_AddStockBalances'),
                    (20, N'20261201021918_AddStockMovements'),
                    (21, N'20261201061816_AddStockReservations'),
                    (22, N'20261201094456_AddQuotationDrafts'),
                    (23, N'20261201162220_AddSupplierProductPrices'),
                    (24, N'20261202011022_AddPurchaseOrderFoundation'),
                    (25, N'20261202014004_AddPurchaseAllocations')
                ) AS known(MigrationCount, MigrationId)
                CROSS JOIN (SELECT COUNT(*) AS MigrationCount, MAX(MigrationId) AS MigrationId
                            FROM [dbo].[__EFMigrationsHistory]) AS actual
                WHERE known.MigrationCount = actual.MigrationCount AND known.MigrationId = actual.MigrationId
                    AND HAS_PERMS_BY_NAME(N'procurement', N'SCHEMA', N'VIEW DEFINITION') = 1
                    AND HAS_PERMS_BY_NAME(N'inventory', N'SCHEMA', N'VIEW DEFINITION') = 1
                    AND (known.MigrationCount < 25 OR (
                        HAS_PERMS_BY_NAME(N'procurement.PurchaseAllocations', N'OBJECT', N'SELECT') = 1
                        AND HAS_PERMS_BY_NAME(N'procurement.PurchaseOrderItems', N'OBJECT', N'SELECT') = 1
                        AND HAS_PERMS_BY_NAME(N'procurement.PurchaseOrders', N'OBJECT', N'SELECT') = 1))
                    AND (SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'procurement')) =
                        CASE WHEN known.MigrationCount >= 25 THEN 7 WHEN known.MigrationCount >= 24 THEN 6 ELSE 4 END
                    AND (SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'inventory')) =
                        CASE WHEN known.MigrationCount >= 21 THEN 4 ELSE known.MigrationCount - 17 END
                    AND NOT EXISTS (
                        SELECT 1 FROM sys.objects AS obj
                        JOIN sys.schemas AS sch ON sch.schema_id = obj.schema_id
                        WHERE obj.type IN (N'U', N'V', N'SN', N'ET')
                            AND ((sch.name = N'inventory' AND (obj.type <> N'U' OR NOT (
                                obj.name = N'Warehouses'
                                OR (obj.name = N'StockBalances' AND known.MigrationCount >= 19)
                                OR (obj.name = N'StockMovements' AND known.MigrationCount >= 20)
                                OR (obj.name = N'StockReservations' AND known.MigrationCount >= 21))))
                            OR (sch.name = N'procurement' AND (obj.type <> N'U'
                                OR NOT (
                                    obj.name IN (N'OrderCycles', N'Requisitions', N'RequisitionItems', N'ApprovalActions')
                                    OR (known.MigrationCount >= 24 AND obj.name IN (N'PurchaseOrders', N'PurchaseOrderItems'))
                                    OR (known.MigrationCount >= 25 AND obj.name = N'PurchaseAllocations')))))
                    )
                """).SingleAsync(token);
        }
        catch (SqlException error) when (error.Number is 208 or 229 or 297)
        {
            // Missing catalog state or insufficient visibility cannot establish absence.
            return 0;
        }
    }
}
