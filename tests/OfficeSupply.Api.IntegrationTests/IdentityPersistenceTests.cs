using System.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class IdentityPersistenceTests
{
    [Fact]
    public async Task IdentityStore_OnDedicatedSqlDatabase_PersistsUserRoleAndEnforcesLockout()
    {
        using var factory = CreateTestFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = services.GetRequiredService<RoleManager<ApplicationRole>>();
        var signIn = services.GetRequiredService<SignInManager<ApplicationUser>>();
        signIn.Context = new DefaultHttpContext { RequestServices = services };
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var suffix = Guid.NewGuid().ToString("N");
        var createdAt = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var department = new Department("D-" + suffix, "Integration Test Department", createdAt, null);
        var employee = new Employee("E-" + suffix, "Integration Test Employee", $"user-{suffix}@example.test",
            department, createdAt, null);
        db.AddRange(department, employee);
        await db.SaveChangesAsync(cancellationToken);
        var user = new ApplicationUser
        {
            EmployeeId = employee.Id,
            UserName = $"user-{suffix}",
            Email = employee.Email,
            CreatedAt = createdAt
        };
        var roleName = $"role-{suffix}";
        var role = new ApplicationRole { Name = roleName, CreatedAt = createdAt };
        var password = Guid.NewGuid().ToString("N");

        var shortPassword = await users.CreateAsync(user, "short");
        Assert.Contains(shortPassword.Errors, error => error.Code == "PasswordTooShort");
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await roles.CreateAsync(role)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, roleName)).Succeeded);
        db.DepartmentManagers.Add(new DepartmentManager(department.Id, user.Id));
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        var saved = await users.FindByEmailAsync(employee.Email.ToUpperInvariant());
        Assert.NotNull(saved);
        Assert.Equal(user.Id, saved.Id);
        Assert.Equal(7, saved.Id.Version);
        Assert.Equal(employee.Id, saved.EmployeeId);
        Assert.True(saved.MustChangePassword);
        Assert.Equal(department.Id, (await db.DepartmentManagers.SingleAsync(
            manager => manager.UserId == saved.Id, cancellationToken)).DepartmentId);
        Assert.True(await users.IsInRoleAsync(saved, roleName));
        Assert.True((await signIn.CheckPasswordSignInAsync(saved, password, lockoutOnFailure: true)).Succeeded);

        var incorrectPassword = Guid.NewGuid().ToString("N");
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var denied = await signIn.CheckPasswordSignInAsync(saved, incorrectPassword, lockoutOnFailure: true);
            Assert.False(denied.Succeeded);
            Assert.False(denied.IsLockedOut);
        }

        Assert.True((await signIn.CheckPasswordSignInAsync(saved, incorrectPassword, lockoutOnFailure: true)).IsLockedOut);
        Assert.True((await signIn.CheckPasswordSignInAsync(saved, password, lockoutOnFailure: true)).IsLockedOut);
        await transaction.RollbackAsync(cancellationToken);
    }

    [Fact]
    public async Task SeededGrants_SystemAdminAndDepartmentManager_PreserveApprovedScopes()
    {
        using var factory = CreateTestFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        var cancellationToken = TestContext.Current.CancellationToken;
        var grants = await (
            from grant in db.RolePermissions
            join role in db.Roles on grant.RoleId equals role.Id
            join permission in db.Permissions on grant.PermissionId equals permission.Id
            where role.NormalizedName == "SYSTEMADMIN" || role.NormalizedName == "DEPARTMENTMANAGER"
            select new { role.NormalizedName, permission.Key, grant.Scope }).ToListAsync(cancellationToken);
        var adminGrants = grants.Where(grant => grant.NormalizedName == "SYSTEMADMIN").ToArray();

        Assert.Equal(["audit.view", "identity.manage", "notifications.read", "notifications.view", "organization.manage", "profile.manage"],
            adminGrants.Select(grant => grant.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Contains(adminGrants, grant => grant.Key == "identity.manage" && grant.Scope == PermissionScope.All);
        Assert.DoesNotContain(adminGrants, grant => grant.Key == "profile.manage" && grant.Scope != PermissionScope.Own);
        var approval = Assert.Single(grants, grant =>
            grant.NormalizedName == "DEPARTMENTMANAGER" && grant.Key == "requisitions.approve");
        Assert.Equal(PermissionScope.Assigned, approval.Scope);
    }

    [Fact]
    public async Task ProvisionAdministrator_InDedicatedDatabase_CreatesOnlyTheInitialAdministrator()
    {
        using var factory = CreateTestFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var provisioner = services.GetRequiredService<InitialAdministratorProvisioner>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var name = $"bootstrap-{Guid.NewGuid():N}";
        var email = $"{name}@example.test";
        var password = Guid.NewGuid().ToString("N");

        Assert.True((await provisioner.CreateAsync(name, email, password, cancellationToken)).Succeeded);
        var user = await users.FindByNameAsync(name);
        Assert.NotNull(user);
        Assert.True(user.MustChangePassword);
        Assert.False(user.EmailConfirmed);
        Assert.True(await users.IsInRoleAsync(user, "SystemAdmin"));
        Assert.True(await users.CheckPasswordAsync(user, password));

        var second = await provisioner.CreateAsync(name + "-second", $"second-{email}", password, cancellationToken);
        Assert.Contains(second.Errors, error => error.Code == "AdministratorAlreadyProvisioned");
        Assert.Null(await users.FindByNameAsync(name + "-second"));
        await transaction.RollbackAsync(cancellationToken);
    }

    private static WebApplicationFactory<Program> CreateTestFactory()
    {
        var testConnection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(testConnection),
            "Set QLVPP_SQL_TEST_CONNECTION_STRING to the dedicated VPP_VIBE_TEST_DB.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(testConnection).InitialCatalog);
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = testConnection })));
    }
}
