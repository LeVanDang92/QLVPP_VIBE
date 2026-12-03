using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Persistence.Identity;

public sealed class RolePermission
{
    private RolePermission()
    {
    }

    internal RolePermission(Guid roleId, Guid permissionId, PermissionScope scope)
    {
        RoleId = roleId;
        PermissionId = permissionId;
        Scope = scope;
    }

    public Guid RoleId { get; private set; }
    public Guid PermissionId { get; private set; }
    public PermissionScope Scope { get; private set; }
}
