using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Application.Features.Requisitions;

public sealed class RequisitionAccess(IPermissionReader permissions)
{
    public async Task<RequisitionReadScope?> ResolveReadAsync(Guid actor, CancellationToken token)
    {
        var scopes = await permissions.GetScopesAsync(actor, RequisitionPermissions.View, token);
        if (scopes.Length == 0)
        {
            return null;
        }

        var all = scopes.Contains(PermissionScope.All);
        return new(all, scopes.Contains(PermissionScope.Own) ? actor : null,
            !all && scopes.Contains(PermissionScope.Department) ? await permissions.GetActiveDepartmentAsync(actor, token) : null);
    }
}
