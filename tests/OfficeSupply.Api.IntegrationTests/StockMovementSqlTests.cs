using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Inventory;

namespace OfficeSupply.Api.IntegrationTests;

public sealed class StockMovementSqlTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 1, 0, 0, TimeSpan.Zero);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ledger_EnforcesIdentityReferencesAndSignedQuantity()
    {
        await using var db = CreateDb();
        var store = new StockMovementStore(db);
        var sourceId = Guid.NewGuid();
        var line = Guid.NewGuid();
        var uncommitted = new StockMovement(Guid.NewGuid(), Guid.NewGuid(), StockMovementType.Receipt, 1m,
            Now, StockMovementSourceType.GoodsReceipt, sourceId, line, StockMovementLeg.Single, null, Now, null);
        Assert.Throws<InvalidOperationException>(() => store.Stage(uncommitted, Token));

        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        var (warehouse, destination, product) = await AddFixturesAsync(db);
        var source = new StockMovement(warehouse, product, StockMovementType.TransferOut, -1.125m, Now,
            StockMovementSourceType.StockTransfer, sourceId, line, StockMovementLeg.Source, null, Now, null);
        var inbound = new StockMovement(destination, product, StockMovementType.TransferIn, 1.125m, Now,
            StockMovementSourceType.StockTransfer, sourceId, line, StockMovementLeg.Destination, null, Now, null);
        store.Stage(source, Token);
        store.Stage(inbound, Token);
        Assert.False(await db.Set<StockMovement>().AnyAsync(row => row.Id == source.Id, Token));
        await db.SaveChangesAsync(Token);
        var read = Assert.IsType<StockMovement>(await store.FindAsync(warehouse, source.Id, Token));
        Assert.NotSame(source, read);
        Assert.Equal(-1.125m, read.QuantityDelta);
        Assert.Null(await store.FindAsync(destination, source.Id, Token));
        Assert.Equal(2, await db.Set<StockMovement>().CountAsync(row => row.SourceItemId == line && row.ReversesMovementId == null, Token));

        var reverse = new StockMovement(warehouse, product, StockMovementType.Reversal, 1.125m, Now,
            StockMovementSourceType.StockTransfer, sourceId, line, StockMovementLeg.ReverseSource, source.Id, Now, null);
        store.Stage(reverse, Token);
        await db.SaveChangesAsync(Token);
        Assert.Equal(source.Id, (await store.FindAsync(warehouse, reverse.Id, Token))?.ReversesMovementId);

        await RejectAsync(2601, () => InsertAsync(db, Guid.NewGuid(), destination, product, Guid.NewGuid(), line,
            StockMovementType.TransferOut, StockMovementSourceType.StockTransfer, StockMovementLeg.Source, -1m));
        await RejectAsync(2601, () => InsertAsync(db, Guid.NewGuid(), warehouse, product, sourceId, Guid.NewGuid(),
            StockMovementType.Reversal, StockMovementSourceType.StockTransfer, StockMovementLeg.ReverseSource, 1m, source.Id));
        await RejectAsync(547, () => ReceiptAsync(Guid.NewGuid(), product, 1m));
        await RejectAsync(547, () => ReceiptAsync(warehouse, Guid.NewGuid(), 1m));
        await RejectAsync(547, () => ReceiptAsync(warehouse, product, 0m));
        await RejectAsync(547, () => ReceiptAsync(warehouse, product, -0.001m));
        await RejectAsync(8115, () => ReceiptAsync(warehouse, product, 1000000000000000.000m));
        await RejectAsync(547, () => InsertAsync(db, Guid.NewGuid(), warehouse, product, sourceId, Guid.NewGuid(),
            StockMovementType.Receipt, StockMovementSourceType.StockTransfer, StockMovementLeg.Single, 1m));
        await RejectAsync(547, () => InsertAsync(db, Guid.NewGuid(), warehouse, product, Guid.Empty, Guid.NewGuid(),
            StockMovementType.Receipt, StockMovementSourceType.GoodsReceipt, StockMovementLeg.Single, 1m));
        await RejectAsync(547, () => InsertAsync(db, Guid.NewGuid(), warehouse, product, sourceId, Guid.NewGuid(),
            StockMovementType.Reversal, StockMovementSourceType.StockTransfer, StockMovementLeg.ReverseSource, 1m, Guid.NewGuid()));
        var self = Guid.NewGuid();
        await RejectAsync(547, () => InsertAsync(db, self, warehouse, product, sourceId, Guid.NewGuid(),
            StockMovementType.Reversal, StockMovementSourceType.StockTransfer, StockMovementLeg.ReverseSource, 1m, self));
        await RejectAsync(547, () => db.Database.ExecuteSqlAsync(
            $"DELETE FROM [inventory].[StockMovements] WHERE [Id] = {source.Id}", Token));
        await RejectAsync(547, () => db.Database.ExecuteSqlAsync(
            $"DELETE FROM [inventory].[Warehouses] WHERE [Id] = {warehouse}", Token));
        await RejectAsync(547, () => db.Database.ExecuteSqlAsync(
            $"DELETE FROM [catalog].[Products] WHERE [Id] = {product}", Token));

        var columnCount = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.columns
            WHERE object_id = OBJECT_ID(N'inventory.StockMovements') AND (
                (name = N'QuantityDelta' AND TYPE_NAME(system_type_id) = N'decimal' AND precision = 18 AND scale = 3)
                OR (name IN (N'OccurredAt', N'CreatedAt') AND TYPE_NAME(system_type_id) = N'datetimeoffset' AND scale = 7)
                OR (name IN (N'MovementType', N'SourceType', N'Leg') AND TYPE_NAME(system_type_id) = N'nvarchar' AND max_length = 64))
            """).SingleAsync(Token);
        Assert.Equal(6, columnCount);
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.columns
            WHERE object_id = OBJECT_ID(N'inventory.StockMovements') AND name IN (N'UpdatedAt', N'UpdatedBy', N'RowVersion', N'IsActive')
            """).SingleAsync(Token));

        await db.Database.ExecuteSqlRawAsync("""
            CREATE USER [S42LedgerRuntimeProbe] WITHOUT LOGIN;
            GRANT SELECT, INSERT ON OBJECT::[inventory].[StockMovements] TO [S42LedgerRuntimeProbe];
            EXECUTE AS USER = N'S42LedgerRuntimeProbe';
            DECLARE @valid bit = CASE WHEN
                HAS_PERMS_BY_NAME(N'inventory.StockMovements', N'OBJECT', N'SELECT') = 1
                AND HAS_PERMS_BY_NAME(N'inventory.StockMovements', N'OBJECT', N'INSERT') = 1
                AND HAS_PERMS_BY_NAME(N'inventory.StockMovements', N'OBJECT', N'UPDATE') = 0
                AND HAS_PERMS_BY_NAME(N'inventory.StockMovements', N'OBJECT', N'DELETE') = 0
                THEN 1 ELSE 0 END;
            REVERT;
            IF @valid = 0 THROW 51000, 'Unexpected ledger permissions for test principal', 1;
            """, Token);
        await transaction.RollbackAsync(Token);

        Task<int> ReceiptAsync(Guid warehouseId, Guid productId, decimal delta) =>
            InsertAsync(db, Guid.NewGuid(), warehouseId, productId, sourceId, Guid.NewGuid(),
                StockMovementType.Receipt, StockMovementSourceType.GoodsReceipt, StockMovementLeg.Single, delta);
    }

    [Fact]
    public async Task Ledger_ConcurrentSameSource_CommitsExactlyOneRow()
    {
        await using var setup = CreateDb();
        var (warehouse, destination, product) = await AddFixturesAsync(setup);
        var source = Guid.NewGuid();
        var line = Guid.NewGuid();
        try
        {
            await using var first = CreateDb();
            await using var second = CreateDb();
            await using var observer = CreateDb();
            await using var firstTransaction = await first.Database.BeginTransactionAsync(Token);
            await using var secondTransaction = await second.Database.BeginTransactionAsync(Token);
            var firstSession = ((SqlConnection)first.Database.GetDbConnection()).ServerProcessId;
            var secondSession = ((SqlConnection)second.Database.GetDbConnection()).ServerProcessId;
            Assert.NotEqual(firstSession, secondSession);
            Assert.Equal(1, await InsertReceiptAsync(first));
            var rival = InsertReceiptAsync(second);
            var observedWait = false;
            for (var attempt = 0; attempt < 100 && !rival.IsCompleted; attempt++)
            {
                var waits = await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests
                    WHERE session_id = {secondSession} AND blocking_session_id = {firstSession} AND wait_type LIKE N'LCK%'
                    """).SingleAsync(Token);
                if (waits > 0)
                {
                    observedWait = true;
                    break;
                }

                await Task.Delay(25, Token);
            }

            await firstTransaction.CommitAsync(Token);
            await RejectAsync(2601, () => rival);
            Assert.True(observedWait, "The second SQL session should wait for the committed unique source key.");
            await secondTransaction.RollbackAsync(Token);
            Assert.Equal(1, await observer.Set<StockMovement>().CountAsync(row => row.SourceItemId == line, Token));
        }
        finally
        {
            await setup.Database.ExecuteSqlAsync($"""
                DELETE FROM [inventory].[StockMovements] WHERE [SourceItemId] = {line} AND [SourceId] = {source} AND [WarehouseId] = {warehouse};
                DELETE FROM [inventory].[Warehouses] WHERE [Id] IN ({warehouse}, {destination});
                DECLARE @category uniqueidentifier, @unit uniqueidentifier;
                SELECT @category = [CategoryId], @unit = [UnitOfMeasureId] FROM [catalog].[Products] WHERE [Id] = {product};
                DELETE FROM [catalog].[Products] WHERE [Id] = {product};
                DELETE FROM [catalog].[Categories] WHERE [Id] = @category;
                DELETE FROM [catalog].[UnitsOfMeasure] WHERE [Id] = @unit;
                """, CancellationToken.None);
        }

        Task<int> InsertReceiptAsync(OfficeSupplyDbContext db) =>
            InsertAsync(db, Guid.NewGuid(), warehouse, product, source, line, StockMovementType.Receipt,
                StockMovementSourceType.GoodsReceipt, StockMovementLeg.Single, 2.125m);
    }

    private static OfficeSupplyDbContext CreateDb()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_STOCK_MOVEMENT_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires a migrated isolated SQL Server catalog for S4.2.");
        var target = new SqlConnectionStringBuilder(connection);
        Assert.StartsWith(@"(localdb)\QLVPP_S42_", target.DataSource, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("QLVPP_S42_", target.InitialCatalog, StringComparison.Ordinal);
        return new OfficeSupplyDbContext(new DbContextOptionsBuilder<OfficeSupplyDbContext>()
            .UseSqlServer(connection, options => options.UseCompatibilityLevel(130)).Options);
    }

    private static async Task<(Guid Warehouse, Guid Destination, Guid Product)> AddFixturesAsync(OfficeSupplyDbContext db)
    {
        var prefix = $"S42-{Guid.NewGuid():N}";
        var actor = Guid.NewGuid();
        var warehouse = new Warehouse(prefix + "-W", "Ledger fixture warehouse", null, Now, actor);
        var destination = new Warehouse(prefix + "-D", "Ledger fixture destination", null, Now, actor);
        warehouse.Deactivate(Now, actor);
        destination.Deactivate(Now, actor);
        var category = new Category(prefix + "-C", "Ledger fixture category", Now, actor);
        var unit = new UnitOfMeasure(prefix + "-U", "Ledger fixture unit", Now, actor);
        var product = new Product(new(prefix + "-P", "Ledger fixture product", category.Id, unit.Id, null, 0m), Now, actor);
        db.AddRange(warehouse, destination, category, unit, product);
        await db.SaveChangesAsync(Token);
        return (warehouse.Id, destination.Id, product.Id);
    }

    private static Task<int> InsertAsync(OfficeSupplyDbContext db, Guid id, Guid warehouse, Guid product, Guid source, Guid line,
        StockMovementType type, StockMovementSourceType sourceType, StockMovementLeg leg, decimal delta, Guid? reverses = null) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT [inventory].[StockMovements] ([Id], [WarehouseId], [ProductId], [MovementType], [QuantityDelta],
                [OccurredAt], [SourceType], [SourceId], [SourceItemId], [Leg], [ReversesMovementId], [CreatedAt])
            VALUES ({id}, {warehouse}, {product}, {type.ToString()},
                {new SqlParameter("@delta", SqlDbType.Decimal) { Precision = 19, Scale = 3, Value = delta }},
                {Now}, {sourceType.ToString()}, {source}, {line}, {leg.ToString()}, {reverses}, {Now})
            """, Token);

    private static async Task RejectAsync(int number, Func<Task<int>> command)
    {
        var error = await Assert.ThrowsAsync<SqlException>(command);
        Assert.Equal(number, error.Number);
    }
}
