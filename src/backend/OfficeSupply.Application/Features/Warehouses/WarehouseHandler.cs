using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Application.Features.Warehouses;

public sealed class WarehouseHandler(IWarehouseStore store, WarehouseAccess access)
{
    public async Task<AdministrationPage<WarehouseData>?> ListAsync(Guid actor, WarehouseQuery query, CancellationToken token)
    {
        var scope = await access.ResolveAsync(actor, read: true, token);
        return scope.Granted ? await store.ListAsync(query, scope, token) : null;
    }

    public async Task<WarehouseResult> FindAsync(Guid actor, Guid id, CancellationToken token)
    {
        var scope = await access.ResolveAsync(actor, read: true, token);
        if (!scope.Granted)
        {
            return new(403);
        }

        var warehouse = await store.FindAsync(id, scope, token);
        return warehouse is null ? new(404) : new(200, warehouse);
    }

    public Task<WarehouseResult> CreateAsync(WarehouseChange change, CancellationToken token) =>
        ValidateAsync(change, store.CreateAsync, token);

    public Task<WarehouseResult> UpdateAsync(WarehouseChange change, CancellationToken token) =>
        ValidateAsync(change, store.UpdateAsync, token);

    public Task<WarehouseResult> DeactivateAsync(WarehouseChange change, CancellationToken token) =>
        store.DeactivateAsync(change, token);

    private static Task<WarehouseResult> ValidateAsync(WarehouseChange change,
        Func<WarehouseChange, CancellationToken, Task<WarehouseResult>> execute, CancellationToken token)
    {
        if (change.DepartmentId == Guid.Empty)
        {
            return Task.FromResult(new WarehouseResult(400, Code: "INVALID_WAREHOUSE_DEPARTMENT"));
        }

        try
        {
            change = change with { Code = Warehouse.NormalizeCode(change.Code ?? ""), Name = Warehouse.NormalizeName(change.Name ?? "") };
        }
        catch (ArgumentException)
        {
            return Task.FromResult(new WarehouseResult(400, Code: "VALIDATION_FAILED"));
        }

        return execute(change, token);
    }
}
