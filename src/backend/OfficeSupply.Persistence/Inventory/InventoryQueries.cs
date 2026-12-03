using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.Warehouses;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Inventory;

internal sealed class InventoryQueries(OfficeSupplyDbContext db) : IInventoryQueries
{
    public Task<AdministrationPage<StockBalanceRow>> BalancesAsync(StockBalanceQuery query, WarehouseScope scope, CancellationToken token)
    {
        var warehouses = Warehouses(scope, query.WarehouseId)
            .Where(warehouse => query.DepartmentId == null || warehouse.DepartmentId == query.DepartmentId);
        var rows = from stock in db.Set<StockBalance>().AsNoTracking()
                   join warehouse in warehouses on stock.WarehouseId equals warehouse.Id
                   join product in db.Products.AsNoTracking() on stock.ProductId equals product.Id
                   join unit in db.UnitsOfMeasure.AsNoTracking() on product.UnitOfMeasureId equals unit.Id
                   where (query.ProductId == null || product.Id == query.ProductId) &&
                       (query.Search == null || product.Code.Contains(query.Search) || product.Name.Contains(query.Search))
                   select new { stock, warehouse, product, unit };

        var ordered = query.Sort == "-code"
            ? rows.OrderByDescending(row => row.product.Code)
            : rows.OrderBy(row => row.product.Code);
        var projected = ordered.ThenBy(row => row.stock.WarehouseId).ThenBy(row => row.stock.ProductId)
            .Select(row => new StockBalanceRow(new InventoryItem(
                row.warehouse.Id, row.warehouse.Code, row.warehouse.Name, row.warehouse.DepartmentId, row.warehouse.IsActive,
                row.product.Id, row.product.Code, row.product.Name, row.product.IsActive,
                row.unit.Id, row.unit.Code, row.unit.Name),
                row.stock.OnHand, row.stock.Reserved, row.stock.OnHand - row.stock.Reserved));
        return PageAsync(projected, query.Page, query.PageSize, token);
    }

    public Task<AdministrationPage<StockMovementRow>> MovementsAsync(StockMovementQuery query, WarehouseScope scope, CancellationToken token)
    {
        var authorizedWarehouses = Warehouses(scope, null);
        var warehouses = Warehouses(scope, query.WarehouseId);
        var movements = db.Set<StockMovement>().AsNoTracking();
        var rows = from movement in movements
                   join warehouse in warehouses on movement.WarehouseId equals warehouse.Id
                   join product in db.Products.AsNoTracking() on movement.ProductId equals product.Id
                   join unit in db.UnitsOfMeasure.AsNoTracking() on product.UnitOfMeasureId equals unit.Id
                   where (query.ProductId == null || movement.ProductId == query.ProductId) &&
                       (query.MovementType == null || movement.MovementType == query.MovementType) &&
                       (query.From == null || movement.OccurredAt >= query.From) &&
                       (query.To == null || movement.OccurredAt < query.To)
                   select new { movement, warehouse, product, unit };

        var ordered = query.Sort == "occurredAt"
            ? rows.OrderBy(row => row.movement.OccurredAt).ThenBy(row => row.movement.Id)
            : rows.OrderByDescending(row => row.movement.OccurredAt).ThenByDescending(row => row.movement.Id);
        var projected = ordered.Select(row => new StockMovementRow(row.movement.Id, new InventoryItem(
            row.warehouse.Id, row.warehouse.Code, row.warehouse.Name, row.warehouse.DepartmentId, row.warehouse.IsActive,
            row.product.Id, row.product.Code, row.product.Name, row.product.IsActive,
            row.unit.Id, row.unit.Code, row.unit.Name), row.movement.MovementType, row.movement.QuantityDelta,
            row.movement.OccurredAt, row.movement.SourceType,
            row.movement.ReversesMovementId != null &&
                movements.Any(original => original.Id == row.movement.ReversesMovementId &&
                    authorizedWarehouses.Any(warehouse => warehouse.Id == original.WarehouseId))
                ? row.movement.ReversesMovementId : null));
        return PageAsync(projected, query.Page, query.PageSize, token);
    }

    public Task<AdministrationPage<InventoryOption>> OptionsAsync(InventoryOptionQuery query, WarehouseScope scope, CancellationToken token)
    {
        var warehouses = Warehouses(scope, query.WarehouseId);
        if (query.Kind == "warehouse")
        {
            var rows = warehouses.Where(row => query.Search == null || row.Code.Contains(query.Search) || row.Name.Contains(query.Search))
                .OrderBy(row => row.Code).ThenBy(row => row.Id).Select(row => new InventoryOption(row.Id, row.Code, row.Name));
            return PageAsync(rows, query.Page, query.PageSize, token);
        }

        var productIds = query.View == "movement"
            ? from movement in db.Set<StockMovement>().AsNoTracking()
              join warehouse in warehouses on movement.WarehouseId equals warehouse.Id
              select movement.ProductId
            : from stock in db.Set<StockBalance>().AsNoTracking()
              join warehouse in warehouses on stock.WarehouseId equals warehouse.Id
              select stock.ProductId;
        var products = db.Products.AsNoTracking().Where(row => productIds.Contains(row.Id) &&
            (query.Search == null || row.Code.Contains(query.Search) || row.Name.Contains(query.Search)))
            .OrderBy(row => row.Code).ThenBy(row => row.Id).Select(row => new InventoryOption(row.Id, row.Code, row.Name));
        return PageAsync(products, query.Page, query.PageSize, token);
    }

    private IQueryable<Warehouse> Warehouses(WarehouseScope scope, Guid? id) =>
        WarehouseStore.ApplyScope(db, db.Warehouses.AsNoTracking(), scope).Where(row => id == null || row.Id == id);

    private static async Task<AdministrationPage<T>> PageAsync<T>(IQueryable<T> rows, int page, int size, CancellationToken token)
    {
        var count = await rows.CountAsync(token);
        var offset = (long)(page - 1) * size;
        var items = offset >= count ? [] : await rows.Skip((int)offset).Take(size).ToArrayAsync(token);
        return new(items, page, size, count);
    }
}
