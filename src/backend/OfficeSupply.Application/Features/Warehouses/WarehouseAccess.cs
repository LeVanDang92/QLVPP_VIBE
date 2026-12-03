using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Application.Features.Warehouses;

public sealed class WarehouseAccess(IPermissionReader permissions)
{
    public const string InventoryView = "inventory.view";

    public async Task<WarehouseScope> ResolveInventoryReadAsync(Guid actor, CancellationToken token)
    {
        var grants = await permissions.GetScopesAsync(actor, InventoryView, token);
        if (grants.Contains(PermissionScope.All))
        {
            return new(true, true, null);
        }

        var department = grants.Contains(PermissionScope.Department);
        var assigned = grants.Contains(PermissionScope.Assigned);
        return new(department || assigned, false,
            department ? await permissions.GetActiveDepartmentAsync(actor, token) : null, assigned ? actor : null);
    }

    public async Task<WarehouseScope> ResolveAsync(Guid actor, bool read, CancellationToken token)
    {
        var scope = await permissions.GetScopesAsync(actor, AdministrationPermissions.Organization, token);
        if (scope.Contains(PermissionScope.All))
        {
            return new(true, true, null);
        }

        var department = scope.Contains(PermissionScope.Department);
        var assigned = false;
        if (read)
        {
            var inventory = await permissions.GetScopesAsync(actor, InventoryView, token);
            if (inventory.Contains(PermissionScope.All))
            {
                return new(true, true, null);
            }

            department |= inventory.Contains(PermissionScope.Department);
            assigned = scope.Contains(PermissionScope.Assigned) || inventory.Contains(PermissionScope.Assigned);
        }

        return new(department || assigned, false,
            department ? await permissions.GetActiveDepartmentAsync(actor, token) : null, assigned ? actor : null);
    }
}
