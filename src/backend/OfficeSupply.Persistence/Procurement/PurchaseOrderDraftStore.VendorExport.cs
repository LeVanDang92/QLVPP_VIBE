using System.Data;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class PurchaseOrderDraftStore
{
    public Task<VendorOrderExport.Result> ReadVendorOrderAsync(Guid actor, Guid id, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => ReadVendorOrderOnceAsync(actor, id, token), token);

    private async Task<VendorOrderExport.Result> ReadVendorOrderOnceAsync(Guid actor, Guid id, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        if (!await HasAllAsync(actor, PurchaseOrderPermissions.View, token) ||
            !await HasAllAsync(actor, PurchaseOrderPermissions.Manage, token) ||
            !await HasAllAsync(actor, SupplierPricePermissions.View, token))
            return new(403);

        // The PO root is the serialization boundary with cancellation. Take its update
        // lock before reading the projection so cancellation cannot flush allocations mid-read.
        var order = await OrderRootForUpdate(id).AsNoTracking()
            .Select(row => new { row.Number, row.SupplierId, row.Status, row.OrderedAt, row.ExpectedDate, row.Currency })
            .SingleOrDefaultAsync(token);
        if (order is null) return new(404);
        if (order.OrderedAt is not { } orderedAt || order.Status is not (
                PurchaseOrderStatus.Confirmed or PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received or PurchaseOrderStatus.Closed))
            return new(409, "PO_EXPORT_INELIGIBLE");

        var supplier = await db.Suppliers.AsNoTracking().Where(row => row.Id == order.SupplierId)
            .Select(row => new { row.Code, row.Name }).SingleOrDefaultAsync(token);
        if (supplier is null) return new(409, "PO_EXPORT_DATA_INCONSISTENT");

        // Aggregate the unit references independently for each PO line. The result
        // is bounded and never contains allocation or requisition identifiers.
        var lines = await db.Database.SqlQuery<VendorOrderSqlLine>($"""
            SELECT TOP ({VendorOrderExport.MaxRows + 1}) p.Code, p.Name, i.Quantity, i.UnitPrice,
                history.UnitCount,
                CAST(CASE WHEN history.FirstProduct<>CONVERT(char(36),i.ProductId)
                    OR history.LastProduct<>CONVERT(char(36),i.ProductId) THEN 1 ELSE 0 END AS bit) AS InvalidProduct,
                history.UnitCode
            FROM [procurement].[PurchaseOrderItems] AS i
            JOIN [catalog].[Products] AS p ON p.Id=i.ProductId
            CROSS APPLY (
                SELECT COUNT(DISTINCT demand.UnitOfMeasureId) AS UnitCount,
                    MIN(CONVERT(char(36),demand.ProductId)) AS FirstProduct,
                    MAX(CONVERT(char(36),demand.ProductId)) AS LastProduct,
                    MIN(unit.Code) AS UnitCode
                FROM [procurement].[PurchaseAllocations] AS allocation
                JOIN [procurement].[RequisitionItems] AS demand ON demand.Id=allocation.RequisitionItemId
                JOIN [catalog].[UnitsOfMeasure] AS unit ON unit.Id=demand.UnitOfMeasureId
                WHERE allocation.PurchaseOrderItemId=i.Id
            ) AS history
            WHERE i.PurchaseOrderId={id}
            ORDER BY p.Code, i.Id
            """).ToArrayAsync(token);

        if (lines.Length > VendorOrderExport.MaxRows) return new(409, "PO_EXPORT_LIMIT_EXCEEDED");
        if (lines.Length == 0 || lines.Any(line => line.UnitCount != 1 || line.InvalidProduct || line.UnitCode is null))
            return new(409, "PO_EXPORT_DATA_INCONSISTENT");

        var data = new VendorOrderExport(order.Number, supplier.Code, supplier.Name, orderedAt, order.ExpectedDate,
            order.Currency, lines.Select(line => new VendorOrderExport.Line(line.Code, line.Name,
                line.UnitCode ?? string.Empty, line.Quantity, line.UnitPrice)).ToArray());
        await transaction.CommitAsync(token);
        return new(200, Order: data);
    }

    private sealed record VendorOrderSqlLine(string Code, string Name, decimal Quantity, decimal UnitPrice,
        int UnitCount, bool InvalidProduct, string? UnitCode);
}
