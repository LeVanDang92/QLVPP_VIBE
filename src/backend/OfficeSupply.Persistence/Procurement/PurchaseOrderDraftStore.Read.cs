using System.Data;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class PurchaseOrderDraftStore
{
    public Task<PurchaseOrderResult> ListAsync(Guid actor, PurchaseOrderQuery query, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => ListOnceAsync(actor, query, token), token);

    private async Task<PurchaseOrderResult> ListOnceAsync(Guid actor, PurchaseOrderQuery query, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var access = await ReadAccessAsync(actor, token);
        if (access is null) return new(403);

        var rows = Scope(actor, access.Value);
        if (query.SupplierId is { } supplierId) rows = rows.Where(row => row.SupplierId == supplierId);
        if (query.WarehouseId is { } warehouseId) rows = rows.Where(row => row.WarehouseId == warehouseId);
        if (query.ProductId is { } productId) rows = rows.Where(row => row.Items.Any(item => item.ProductId == productId));
        if (query.Status is { } status) rows = rows.Where(row => row.Status == status);
        if (query.From is { } fromDate) rows = rows.Where(row => row.ExpectedDate >= fromDate);
        if (query.To is { } toDate) rows = rows.Where(row => row.ExpectedDate < toDate);
        if (query.Search is { Length: > 0 } search) rows = rows.Where(row => row.Number.Contains(search) ||
            db.Suppliers.Any(supplier => supplier.Id == row.SupplierId &&
                (supplier.Code.Contains(search) || supplier.Name.Contains(search))));

        var count = await rows.CountAsync(token);
        var page = await Headers(rows.OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)).ToArrayAsync(token);
        await transaction.CommitAsync(token);
        return new(200, Page: new AdministrationPage<PurchaseOrderSummary>(page, query.Page, query.PageSize, count));
    }

    public Task<PurchaseOrderResult> FindAsync(Guid actor, Guid id, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => FindOnceAsync(actor, id, token), token);

    private async Task<PurchaseOrderResult> FindOnceAsync(Guid actor, Guid id, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var access = await ReadAccessAsync(actor, token);
        if (access is null) return new(403);
        if (!await Scope(actor, access.Value).AnyAsync(row => row.Id == id, token)) return new(404);

        var priceAccess = await HasAllAsync(actor, SupplierPricePermissions.View, token);
        var quoteAccess = priceAccess && await HasAllAsync(actor, QuotationPermissions.Manage, token);
        var detail = await ReadDetailAsync(id, access.Value == PermissionScope.All, priceAccess, quoteAccess, token);
        await transaction.CommitAsync(token);
        return detail is null ? new(404) : new(200, Detail: detail);
    }

    private async Task<PermissionScope?> ReadAccessAsync(Guid actor, CancellationToken token)
    {
        var scopes = await permissions.GetScopesAsync(actor, PurchaseOrderPermissions.View, token);
        if (scopes.Contains(PermissionScope.All)) return PermissionScope.All;
        return scopes.Contains(PermissionScope.Assigned) ? PermissionScope.Assigned : null;
    }

    private IQueryable<PurchaseOrder> Scope(Guid actor, PermissionScope scope)
    {
        var rows = db.Set<PurchaseOrder>().AsNoTracking();
        return scope == PermissionScope.All ? rows : rows.Where(row => row.OrderedAt != null && row.Status != PurchaseOrderStatus.Draft &&
            db.Warehouses.Any(warehouse => warehouse.Id == row.WarehouseId && warehouse.IsActive) &&
            db.UserWarehouseAssignments.Any(assignment => assignment.UserId == actor && assignment.WarehouseId == row.WarehouseId));
    }

    private static IQueryable<PurchaseOrderSummary> Headers(IQueryable<PurchaseOrder> rows) =>
        rows.Select(row => new PurchaseOrderSummary(row.Id, row.Number, row.SupplierId, row.WarehouseId,
            row.Status, row.Currency, row.OrderedAt, row.ExpectedDate, row.CreatedAt, Convert.ToBase64String(EF.Property<byte[]>(row, "RowVersion"))));

    private async Task<PurchaseOrderDetail?> ReadDetailAsync(Guid id, bool allocationAccess, bool priceAccess, bool quoteAccess,
        CancellationToken token)
    {
        var rows = db.Set<PurchaseOrder>().AsNoTracking().Where(row => row.Id == id);
        var header = await Headers(rows).SingleOrDefaultAsync(token);
        if (header is null) return null;

        var notes = allocationAccess ? await rows.Select(row => row.Notes).SingleAsync(token) : null;
        var items = await db.Set<PurchaseOrderItem>().AsNoTracking().Where(row => row.PurchaseOrderId == id)
            .OrderBy(row => row.ProductId).Select(row => new
            {
                row.Id,
                row.ProductId,
                row.Quantity,
                UnitPrice = priceAccess ? (decimal?)row.UnitPrice : null,
                QuotationItemId = quoteAccess ? row.QuotationItemId : null,
                PriceId = priceAccess ? row.PriceId : null
            }).ToArrayAsync(token);
        var allocations = allocationAccess ? (await (
            from link in db.Set<PurchaseAllocation>().AsNoTracking()
            join item in db.Set<PurchaseOrderItem>().AsNoTracking() on link.PurchaseOrderItemId equals item.Id
            where item.PurchaseOrderId == id
            orderby link.RequisitionItemId
            select new
            {
                ItemId = item.Id,
                Data = new PurchaseAllocationData(link.Id, link.RequisitionItemId, link.Quantity, link.ReceivedQuantity, link.CancelledQuantity)
            }).ToArrayAsync(token)).ToLookup(row => row.ItemId, row => row.Data) : null;
        var detail = items.Select(row => new PurchaseOrderItemData(row.Id, row.ProductId, row.Quantity, row.UnitPrice,
            row.UnitPrice is { } price ? PurchaseOrderMoney.LineAmount(row.Quantity, price) : null, row.QuotationItemId, row.PriceId,
            allocations?[row.Id].ToArray())).ToArray();
        var total = priceAccess ? PurchaseOrderMoney.Total(detail.Select(row =>
            new PurchaseOrderLine(row.ProductId, row.Quantity, row.UnitPrice.GetValueOrDefault()))) : (decimal?)null;
        return new(header, notes, total, detail);
    }
}
