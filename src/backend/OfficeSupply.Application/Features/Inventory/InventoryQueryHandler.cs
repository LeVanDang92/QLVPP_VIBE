using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Warehouses;

namespace OfficeSupply.Application.Features.Inventory;

public sealed class InventoryQueryHandler(WarehouseAccess access, IInventoryQueries queries)
{
    public async Task<AdministrationPage<StockBalanceRow>?> BalancesAsync(Guid actor, StockBalanceQuery query, CancellationToken token)
    {
        var scope = await access.ResolveInventoryReadAsync(actor, token);
        return scope.Granted ? await queries.BalancesAsync(query, scope, token) : null;
    }

    public async Task<AdministrationPage<StockMovementRow>?> MovementsAsync(Guid actor, StockMovementQuery query, CancellationToken token)
    {
        var scope = await access.ResolveInventoryReadAsync(actor, token);
        return scope.Granted ? await queries.MovementsAsync(query, scope, token) : null;
    }

    public async Task<AdministrationPage<InventoryOption>?> OptionsAsync(Guid actor, InventoryOptionQuery query, CancellationToken token)
    {
        var scope = await access.ResolveInventoryReadAsync(actor, token);
        return scope.Granted ? await queries.OptionsAsync(query, scope, token) : null;
    }
}
