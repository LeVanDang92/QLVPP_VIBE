using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Warehouses;

namespace OfficeSupply.Application.Features.Inventory;

public interface IInventoryQueries
{
    Task<AdministrationPage<StockBalanceRow>> BalancesAsync(StockBalanceQuery query, WarehouseScope scope, CancellationToken token);
    Task<AdministrationPage<StockMovementRow>> MovementsAsync(StockMovementQuery query, WarehouseScope scope, CancellationToken token);
    Task<AdministrationPage<InventoryOption>> OptionsAsync(InventoryOptionQuery query, WarehouseScope scope, CancellationToken token);
}
