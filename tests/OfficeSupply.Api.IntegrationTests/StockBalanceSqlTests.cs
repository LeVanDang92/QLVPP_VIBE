using System.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence;

namespace OfficeSupply.Api.IntegrationTests;

public sealed class StockBalanceSqlTests
{
    [Fact]
    public async Task Balance_EnforcesSqlSchemaAndRejectsStaleWrites()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_STOCK_BALANCE_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires a migrated isolated SQL Server catalog for S4.1.");
        var target = new SqlConnectionStringBuilder(connection);
        Assert.StartsWith(@"(localdb)\QLVPP_S41_", target.DataSource, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("QLVPP_S41_", target.InitialCatalog, StringComparison.Ordinal);

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connection })));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal(target.InitialCatalog, db.Database.GetDbConnection().Database);
        var token = TestContext.Current.CancellationToken;
        await using var transaction = await db.Database.BeginTransactionAsync(token);

        var now = new DateTimeOffset(2026, 12, 1, 1, 0, 0, TimeSpan.Zero);
        var code = $"S41-{Guid.NewGuid():N}";
        var actor = Guid.NewGuid();
        var warehouse = new Warehouse(code + "-W1", "SQL fixture warehouse", null, now, actor);
        var alternateWarehouse = new Warehouse(code + "-W2", "SQL fixture warehouse", null, now, actor);
        warehouse.Deactivate(now, actor);
        alternateWarehouse.Deactivate(now, actor);
        var category = new Category(code + "-C", "SQL fixture category", now, actor);
        var unit = new UnitOfMeasure(code + "-U", "SQL fixture unit", now, actor);
        var product = new Product(new(code + "-P1", "SQL fixture product", category.Id, unit.Id, null, 0m), now, actor);
        var alternateProduct = new Product(new(code + "-P2", "SQL fixture product", category.Id, unit.Id, null, 0m), now, actor);
        db.AddRange(warehouse, alternateWarehouse, category, unit, product, alternateProduct);
        await db.SaveChangesAsync(token);

        var reader = scope.ServiceProvider.GetRequiredService<IStockBalanceReader>();
        Assert.Equal(new StockBalanceLookup(true, null), await reader.FindAsync(warehouse.Id, product.Id, token));
        Assert.Equal(new StockBalanceLookup(false, null), await reader.FindAsync(Guid.NewGuid(), product.Id, token));
        Assert.Equal(new StockBalanceLookup(false, null), await reader.FindAsync(warehouse.Id, Guid.NewGuid(), token));
        Assert.False(await db.Set<StockBalance>().AnyAsync(row => row.WarehouseId == warehouse.Id, token));

        db.Add(StockBalance.CreateZero(warehouse.Id, product.Id, now, actor));
        await db.SaveChangesAsync(token);
        Assert.Equal(1, await InsertAsync(warehouse.Id, alternateProduct.Id, 1.100m, 0.301m));
        Assert.Equal(1, await InsertAsync(alternateWarehouse.Id, product.Id, 1m, 1m));
        var existing = await reader.FindAsync(warehouse.Id, alternateProduct.Id, token);
        Assert.True(existing.ReferencesExist);
        var projection = Assert.IsType<StockBalance>(existing.Balance);
        Assert.Equal(0.799m, projection.Available);
        Assert.Equal(now, projection.CreatedAt);
        Assert.Equal(actor, projection.CreatedBy);
        Assert.DoesNotContain(db.ChangeTracker.Entries<StockBalance>(), entry => ReferenceEquals(entry.Entity, projection));

        await RejectAsync(2627, () => InsertAsync(warehouse.Id, product.Id, 0m, 0m));
        await RejectAsync(547, () => InsertAsync(Guid.NewGuid(), product.Id, 0m, 0m));
        await RejectAsync(547, () => InsertAsync(warehouse.Id, Guid.NewGuid(), 0m, 0m));
        await RejectAsync(547, () => InsertAsync(alternateWarehouse.Id, alternateProduct.Id, -0.001m, 0m));
        await RejectAsync(547, () => InsertAsync(alternateWarehouse.Id, alternateProduct.Id, 1m, -0.001m));
        await RejectAsync(547, () => InsertAsync(alternateWarehouse.Id, alternateProduct.Id, 1m, 1.001m));
        await RejectAsync(8115, () => InsertAsync(alternateWarehouse.Id, alternateProduct.Id, 1000000000000000.000m, 0m));
        await RejectAsync(547, () => db.Database.ExecuteSqlAsync(
            $"DELETE FROM [inventory].[Warehouses] WHERE [Id] = {warehouse.Id}", token));
        await RejectAsync(547, () => db.Database.ExecuteSqlAsync(
            $"DELETE FROM [catalog].[Products] WHERE [Id] = {product.Id}", token));

        var definition = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.columns
            WHERE object_id = OBJECT_ID(N'inventory.StockBalances') AND (
                (name IN (N'OnHand', N'Reserved') AND TYPE_NAME(system_type_id) = N'decimal'
                    AND precision = 18 AND scale = 3 AND is_nullable = 0)
                OR (name = N'RowVersion' AND TYPE_NAME(system_type_id) = N'timestamp' AND is_nullable = 0))
            """).SingleAsync(token);
        Assert.Equal(3, definition);
        var derivedColumns = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.columns
            WHERE object_id = OBJECT_ID(N'inventory.StockBalances') AND name IN (N'Id', N'Available')
            """).SingleAsync(token);
        Assert.Equal(0, derivedColumns);

        var stale = await db.Set<StockBalance>().SingleAsync(
            row => row.WarehouseId == warehouse.Id && row.ProductId == alternateProduct.Id, token);
        var version = Assert.IsType<byte[]>(db.Entry(stale).Property<byte[]>("RowVersion").CurrentValue);
        Assert.Equal(8, version.Length);
        var winnerAt = now.AddMinutes(1);
        Assert.Equal(1, await db.Database.ExecuteSqlAsync($"""
            UPDATE [inventory].[StockBalances]
            SET [Reserved] = {0.500m}, [UpdatedAt] = {winnerAt}
            WHERE [WarehouseId] = {warehouse.Id} AND [ProductId] = {alternateProduct.Id}
            """, token));
        var durable = await db.Entry(stale).GetDatabaseValuesAsync(token);
        Assert.NotNull(durable);
        Assert.False(version.SequenceEqual(durable.GetValue<byte[]>("RowVersion")));

        db.Entry(stale).Property(row => row.UpdatedAt).CurrentValue = now.AddMinutes(2);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(token));
        var current = Assert.IsType<StockBalance>((await reader.FindAsync(warehouse.Id, alternateProduct.Id, token)).Balance);
        Assert.Equal(winnerAt, current.UpdatedAt);
        Assert.Equal(0.500m, current.Reserved);
        Assert.Equal(0.600m, current.Available);
        await transaction.RollbackAsync(token);

        Task<int> InsertAsync(Guid warehouseId, Guid productId, decimal onHand, decimal reserved) =>
            db.Database.ExecuteSqlAsync($"""
                INSERT [inventory].[StockBalances] ([WarehouseId], [ProductId], [OnHand], [Reserved], [CreatedAt], [CreatedBy])
                VALUES ({warehouseId}, {productId}, {QuantityParameter("@onHand", onHand)},
                    {QuantityParameter("@reserved", reserved)}, {now}, {actor})
                """, token);
    }

    private static async Task RejectAsync(int number, Func<Task<int>> command)
    {
        var error = await Assert.ThrowsAsync<SqlException>(command);
        Assert.Equal(number, error.Number);
    }

    private static SqlParameter QuantityParameter(string name, decimal value) =>
        new(name, SqlDbType.Decimal) { Precision = 19, Scale = 3, Value = value };
}
