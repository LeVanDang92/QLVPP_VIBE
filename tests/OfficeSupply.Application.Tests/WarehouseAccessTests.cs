using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Warehouses;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Application.Tests;

public sealed class WarehouseAccessTests
{
    [Theory]
    [InlineData(PermissionScope.All, null, true, true)]
    [InlineData(null, PermissionScope.All, true, true)]
    [InlineData(null, PermissionScope.All, false, false)]
    [InlineData(PermissionScope.Assigned, null, false, false)]
    public async Task ResolveAsync_UsesOnlyEligiblePermissionScopePairs(
        PermissionScope? organization, PermissionScope? inventory, bool read, bool all)
    {
        var access = new WarehouseAccess(new Permissions(organization, inventory, Guid.NewGuid()));
        var scope = await access.ResolveAsync(Guid.NewGuid(), read, TestContext.Current.CancellationToken);

        Assert.Equal(all, scope.Granted);
        Assert.Equal(all, scope.Includes(null));
        Assert.Equal(all, scope.Includes(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(PermissionScope.Assigned, null)]
    [InlineData(null, PermissionScope.Assigned)]
    public async Task ResolveAsync_AssignedReadUsesOnlyTheTrustedActor(
        PermissionScope? organization, PermissionScope? inventory)
    {
        var actor = Guid.NewGuid();
        var access = new WarehouseAccess(new Permissions(organization, inventory, Guid.NewGuid()));
        var scope = await access.ResolveAsync(actor, read: true, TestContext.Current.CancellationToken);

        Assert.True(scope.Granted);
        Assert.False(scope.All);
        Assert.Equal(actor, scope.AssignedUserId);
        Assert.Null(scope.DepartmentId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResolveAsync_DepartmentGrantRequiresCurrentActiveMembership(bool activeMembership)
    {
        var own = Guid.NewGuid();
        var access = new WarehouseAccess(new Permissions(null, PermissionScope.Department, activeMembership ? own : null));
        var scope = await access.ResolveAsync(Guid.NewGuid(), read: true, TestContext.Current.CancellationToken);

        Assert.True(scope.Granted);
        Assert.False(scope.All);
        Assert.Equal(activeMembership, scope.Includes(own));
        Assert.False(scope.Includes(null));
        Assert.False(scope.Includes(Guid.NewGuid()));
    }

    private sealed class Permissions(PermissionScope? organization, PermissionScope? inventory, Guid? department) : IPermissionReader
    {
        public Task<PermissionScope[]> GetScopesAsync(Guid userId, string permission, CancellationToken cancellationToken)
        {
            var scope = permission switch
            {
                AdministrationPermissions.Organization => organization,
                WarehouseAccess.InventoryView => inventory,
                _ => PermissionScope.All
            };
            return Task.FromResult<PermissionScope[]>(scope is { } value ? [value] : []);
        }

        public Task<Guid?> GetActiveDepartmentAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(department);
    }
}
