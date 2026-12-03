using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class UserWarehouseAssignmentSchemaTests
{
    [Fact]
    public async Task Assignments_EnforceCompositeKeyAndRestrictedForeignKeys()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires VPP_VIBE_TEST_DB.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(connection).InitialCatalog);
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connection })));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var token = TestContext.Current.CancellationToken;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var now = DateTimeOffset.UtcNow;
        var name = $"ASG-{Guid.NewGuid():N}";
        var user = new ApplicationUser { UserName = name, Email = name + "@example.test", CreatedAt = now };
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True((await users.CreateAsync(user)).Succeeded);

        var warehouse = new Warehouse(name, "Assignment SQL fixture", null, now, user.Id);
        warehouse.Deactivate(now, user.Id);
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync(token);

        Assert.Equal(1, await InsertAsync(user.Id, warehouse.Id));
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => InsertAsync(user.Id, warehouse.Id));
        Assert.Equal(2627, duplicate.Number);
        var missingUser = await Assert.ThrowsAsync<SqlException>(() => InsertAsync(Guid.NewGuid(), warehouse.Id));
        var missingWarehouse = await Assert.ThrowsAsync<SqlException>(() => InsertAsync(user.Id, Guid.NewGuid()));
        Assert.Equal(547, missingUser.Number);
        Assert.Equal(547, missingWarehouse.Number);

        var deleteUser = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"DELETE FROM [identity].[Users] WHERE [Id] = {user.Id};", token));
        var deleteWarehouse = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"DELETE FROM [inventory].[Warehouses] WHERE [Id] = {warehouse.Id};", token));
        Assert.Equal(547, deleteUser.Number);
        Assert.Equal(547, deleteWarehouse.Number);
        await transaction.RollbackAsync(token);

        Task<int> InsertAsync(Guid userId, Guid warehouseId) => db.Database.ExecuteSqlAsync($"""
            INSERT INTO [identity].[UserWarehouseAssignments] ([UserId], [WarehouseId])
            VALUES ({userId}, {warehouseId});
            """, token);
    }
}
