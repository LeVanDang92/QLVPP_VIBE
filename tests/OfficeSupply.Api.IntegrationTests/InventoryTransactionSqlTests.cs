using System.Data;
using System.Data.SqlTypes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Inventory;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class InventoryTransactionSqlTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 1, 0, 0, TimeSpan.Zero);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stage_RejectsMissingTransactionAndDirtyReadIsolation()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = CreateDb();
        var movement = fixture.Movement(fixture.Warehouse, 1m);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Engine(db).StageAsync([movement], Token));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadUncommitted, Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Engine(db).StageAsync([movement], Token));
        Assert.False(db.ChangeTracker.HasChanges());
        await transaction.RollbackAsync(Token);
    }

    [Fact]
    public async Task Post_MissingAndExistingKey_SerializesIncreasesAndDecreases()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var first = CreateDb();
        await using var observer = CreateDb();
        await using (var transaction = await first.Database.BeginTransactionAsync(Token))
        {
            var movement = fixture.Movement(fixture.Warehouse, 5.125m);
            await Engine(first).StageAsync([movement], Token);
            var session = NewSessionSignal();
            var rival = PostAsync([fixture.Movement(fixture.Warehouse, 3.125m)], session);
            var waited = await WaitForBlockAsync(observer, rival, await session.Task.WaitAsync(TimeSpan.FromSeconds(10), Token), Session(first));
            await first.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
            await rival;
            Assert.True(waited);
        }

        await CheckAsync(fixture, fixture.Warehouse, 8.250m, movementCount: 2);
        await PostAsync([fixture.Movement(fixture.OtherWarehouse, 1m)]);
        await using (var transaction = await first.Database.BeginTransactionAsync(Token))
        {
            await Engine(first).StageAsync([fixture.Movement(fixture.Warehouse, -6m)], Token);
            var session = NewSessionSignal();
            var rival = PostAsync([fixture.Movement(fixture.Warehouse, -6m)], session);
            var waited = await WaitForBlockAsync(observer, rival, await session.Task.WaitAsync(TimeSpan.FromSeconds(10), Token), Session(first));
            await PostAsync([fixture.Movement(fixture.OtherWarehouse, 1m)]).WaitAsync(TimeSpan.FromSeconds(8), Token);
            await first.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
            await RejectAsync(InventoryPostingException.InsufficientStock, () => rival);
            Assert.True(waited);
        }

        await CheckAsync(fixture, fixture.Warehouse, 2.250m, movementCount: 3);
        await CheckAsync(fixture, fixture.OtherWarehouse, 2m, movementCount: 2);
    }

    [Fact]
    public async Task Post_MultiKeyBatch_UsesCanonicalOrderAndCommitsBothTransferLegs()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ordered = new[] { fixture.Warehouse, fixture.OtherWarehouse }.Order().ToArray();
        var lower = ordered[0];
        var upper = ordered[1];
        await PostAsync([fixture.Movement(lower, 10m), fixture.Movement(upper, 10m)]);
        await using var blocker = CreateDb();
        await using var observer = CreateDb();
        await using (var transaction = await blocker.Database.BeginTransactionAsync(Token))
        {
            await Engine(blocker).StageAsync([fixture.Movement(lower, 1m)], Token);
            var session = NewSessionSignal();
            var descending = PostAsync(fixture.Transfer(upper, lower, 2.125m), session);
            var waited = await WaitForBlockAsync(observer, descending, await session.Task.WaitAsync(TimeSpan.FromSeconds(10), Token), Session(blocker));

            // If the descending request acquired its higher key first, this separate post would block.
            await PostAsync([fixture.Movement(upper, 1m)]).WaitAsync(TimeSpan.FromSeconds(8), Token);
            await blocker.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
            await descending;
            Assert.True(waited);
        }

        var ascending = PostAsync(fixture.Transfer(lower, upper, 1m));
        var reverse = PostAsync(fixture.Transfer(upper, lower, 0.5m));
        await Task.WhenAll(ascending, reverse);
        await CheckAsync(fixture, lower, 12.625m, movementCount: 5);
        await CheckAsync(fixture, upper, 9.375m, movementCount: 5);
    }

    [Fact]
    public async Task Post_RefreshesStaleTrackingAndChecksBackdatingAfterWaiting()
    {
        await using var fixture = await Fixture.CreateAsync();
        await PostAsync([fixture.Movement(fixture.Warehouse, 2m)]);
        await using var staleDb = CreateDb();
        var stale = await BalanceAsync(staleDb, fixture, fixture.Warehouse, tracking: true);
        Assert.Equal(2m, stale?.OnHand);
        await PostAsync([fixture.Movement(fixture.Warehouse, 3m)]);
        await using (var transaction = await staleDb.Database.BeginTransactionAsync(Token))
        {
            var equalTime = fixture.Movement(fixture.Warehouse, 1m);
            await Engine(staleDb).StageAsync([equalTime], Token);
            await staleDb.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
        }
        Assert.Equal(2m, stale?.OnHand);

        await using var observer = CreateDb();
        await using var first = CreateDb();
        await using (var transaction = await first.Database.BeginTransactionAsync(Token))
        {
            var later = fixture.Movement(fixture.Warehouse, 1m, Now.AddMinutes(1));
            await Engine(first).StageAsync([later], Token);
            var session = NewSessionSignal();
            var earlier = PostAsync([fixture.Movement(fixture.Warehouse, 1m)], session);
            var waited = await WaitForBlockAsync(observer, earlier, await session.Task.WaitAsync(TimeSpan.FromSeconds(10), Token), Session(first));
            await first.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
            await RejectAsync(InventoryPostingException.Backdated, () => earlier);
            Assert.True(waited);
        }

        await CheckAsync(fixture, fixture.Warehouse, 7m, movementCount: 4);
    }

    [Fact]
    public async Task Post_InvalidBatchReservedOrMissingReference_DoesNotStageAnyPhysicalEffects()
    {
        await using var fixture = await Fixture.CreateAsync();
        await PostAsync([fixture.Movement(fixture.Warehouse, 10m)]);
        await using var db = CreateDb();
        await db.Database.ExecuteSqlAsync($"""
            UPDATE [inventory].[StockBalances] SET [Reserved] = {7m}
            WHERE [WarehouseId] = {fixture.Warehouse} AND [ProductId] = {fixture.Product}
            """, Token);
        await using (var transaction = await db.Database.BeginTransactionAsync(Token))
        {
            await RejectAsync(InventoryPostingException.InsufficientStock, () => Engine(db).StageAsync(
                [fixture.Movement(fixture.OtherWarehouse, 2m), fixture.Movement(fixture.Warehouse, -4m)], Token));
            Assert.False(db.ChangeTracker.HasChanges());
            await transaction.RollbackAsync(Token);
        }

        await RejectAsync(InventoryPostingException.MissingReference,
            () => PostAsync([fixture.Movement(Guid.NewGuid(), 1m)]));
        await PostAsync([fixture.Movement(fixture.Warehouse, -3m)]);
        await CheckAsync(fixture, fixture.Warehouse, 7m, movementCount: 2, reserved: 7m);
        await CheckAsync(fixture, fixture.OtherWarehouse, 0m, movementCount: 0, missing: true);
    }

    [Fact]
    public async Task Post_EqualTimesWithinBatch_UsesLedgerIdAsTieBreaker()
    {
        await using var fixture = await Fixture.CreateAsync();
        await PostAsync([fixture.Movement(fixture.Warehouse, 5m)]);
        var receipt = new StockMovement(fixture.Warehouse, fixture.Product, StockMovementType.Receipt, 2m, Now,
            StockMovementSourceType.GoodsReceipt, Guid.NewGuid(), Guid.NewGuid(), StockMovementLeg.Single,
            null, Now, fixture.Actor);
        var issue = new StockMovement(fixture.Warehouse, fixture.Product, StockMovementType.Issue, -1m, Now,
            StockMovementSourceType.StockIssue, Guid.NewGuid(), Guid.NewGuid(), StockMovementLeg.Single,
            null, Now, Guid.NewGuid());
        var reversed = new[] { receipt, issue }.OrderByDescending(movement => new SqlGuid(movement.Id)).ToArray();
        await PostAsync(reversed);
        await using var db = CreateDb();
        var balance = await BalanceAsync(db, fixture, fixture.Warehouse);
        Assert.Equal(reversed[0].CreatedBy, balance?.UpdatedBy);
        await CheckAsync(fixture, fixture.Warehouse, 6m, movementCount: 3);
    }

    [Fact]
    public async Task Post_MissingBalanceWithExistingLedger_RejectsInsteadOfRebuilding()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using (var db = CreateDb())
        await using (var transaction = await db.Database.BeginTransactionAsync(Token))
        {
            new StockMovementStore(db).Stage(fixture.Movement(fixture.Warehouse, 3m), Token);
            await db.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
        }

        await RejectAsync(InventoryPostingException.MissingBalanceProjection,
            () => PostAsync([fixture.Movement(fixture.Warehouse, 1m)]));
        await using var observer = CreateDb();
        Assert.Null(await BalanceAsync(observer, fixture, fixture.Warehouse));
        Assert.Equal(1, await observer.Set<StockMovement>().CountAsync(row => row.WarehouseId == fixture.Warehouse, Token));
    }

    private static InventoryTransaction Engine(OfficeSupplyDbContext db) =>
        new(db, new StockMovementStore(db), new FixtureClock());

    private static async Task PostAsync(IReadOnlyCollection<StockMovement> movements, TaskCompletionSource<int>? session = null)
    {
        await using var db = CreateDb();
        await SqlInventoryPosting.RunAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            session?.TrySetResult(Session(db));
            await Engine(db).StageAsync(movements, Token);
            await db.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
            return true;
        }, Token);
    }

    private static TaskCompletionSource<int> NewSessionSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static int Session(OfficeSupplyDbContext db) =>
        ((SqlConnection)db.Database.GetDbConnection()).ServerProcessId;

    private static async Task<bool> WaitForBlockAsync(OfficeSupplyDbContext observer, Task contender, int waiting, int holder)
    {
        for (var attempt = 0; attempt < 100 && !contender.IsCompleted; attempt++)
        {
            var waits = await observer.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests
                WHERE session_id = {waiting} AND blocking_session_id = {holder} AND wait_type LIKE N'LCK%'
                """).SingleAsync(Token);
            if (waits > 0) return true;
            await Task.Delay(25, Token);
        }

        return false;
    }

    private static async Task RejectAsync(string code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<InventoryPostingException>(action)).Code);

    private static Task<StockBalance?> BalanceAsync(OfficeSupplyDbContext db, Fixture fixture, Guid warehouse, bool tracking = false)
    {
        var query = db.Set<StockBalance>().AsQueryable();
        if (!tracking) query = query.AsNoTracking();
        return query.SingleOrDefaultAsync(row => row.WarehouseId == warehouse && row.ProductId == fixture.Product, Token);
    }

    private static async Task CheckAsync(Fixture fixture, Guid warehouse, decimal onHand, int movementCount,
        decimal reserved = 0m, bool missing = false)
    {
        await using var db = CreateDb();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, Token);
        var balance = await BalanceAsync(db, fixture, warehouse);
        if (missing)
        {
            Assert.Null(balance);
        }
        else
        {
            Assert.NotNull(balance);
            Assert.Equal(onHand, balance.OnHand);
            Assert.Equal(reserved, balance.Reserved);
        }

        var ledger = db.Set<StockMovement>().AsNoTracking().Where(row => row.WarehouseId == warehouse && row.ProductId == fixture.Product);
        Assert.Equal(movementCount, await ledger.CountAsync(Token));
        Assert.Equal(onHand, await ledger.SumAsync(row => row.QuantityDelta, Token));
        await transaction.CommitAsync(Token);
    }

    private static OfficeSupplyDbContext CreateDb()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_INVENTORY_TRANSACTION_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires a migrated isolated SQL Server catalog for S4.3.");
        var target = new SqlConnectionStringBuilder(connection);
        Assert.StartsWith(@"(localdb)\QLVPP_S43_", target.DataSource, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("QLVPP_S43_", target.InitialCatalog, StringComparison.Ordinal);
        return new OfficeSupplyDbContext(new DbContextOptionsBuilder<OfficeSupplyDbContext>()
            .UseSqlServer(connection, options => options.UseCompatibilityLevel(130)).Options);
    }

    private sealed class FixtureClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Fixture(Guid Warehouse, Guid OtherWarehouse, Guid Product, Guid Category, Guid Unit, Guid Actor)
        : IAsyncDisposable
    {
        internal static async Task<Fixture> CreateAsync()
        {
            await using var db = CreateDb();
            var prefix = $"S43-{Guid.NewGuid():N}";
            var actor = Guid.NewGuid();
            var warehouse = new Warehouse(prefix + "-1", "Inventory fixture", null, Now, actor);
            var other = new Warehouse(prefix + "-2", "Inventory fixture", null, Now, actor);
            warehouse.Deactivate(Now, actor);
            other.Deactivate(Now, actor);
            var category = new Category(prefix + "-C", "Inventory fixture", Now, actor);
            var unit = new UnitOfMeasure(prefix + "-U", "Inventory fixture", Now, actor);
            var product = new Product(new(prefix + "-P", "Inventory fixture", category.Id, unit.Id, null, 0m), Now, actor);
            db.AddRange(warehouse, other, category, unit, product);
            await db.SaveChangesAsync(Token);
            return new(warehouse.Id, other.Id, product.Id, category.Id, unit.Id, actor);
        }

        internal StockMovement Movement(Guid warehouse, decimal delta, DateTimeOffset? occurredAt = null, Guid? line = null, Guid? source = null) =>
            new(warehouse, Product, delta > 0m ? StockMovementType.Receipt : StockMovementType.Issue, delta, occurredAt ?? Now,
                delta > 0m ? StockMovementSourceType.GoodsReceipt : StockMovementSourceType.StockIssue, source ?? Guid.NewGuid(),
                line ?? Guid.NewGuid(), StockMovementLeg.Single, null, occurredAt ?? Now, Actor);

        internal StockMovement[] Transfer(Guid sourceWarehouse, Guid destinationWarehouse, decimal quantity)
        {
            var document = Guid.NewGuid();
            var item = Guid.NewGuid();
            return [
                new StockMovement(sourceWarehouse, Product, StockMovementType.TransferOut, -quantity, Now,
                    StockMovementSourceType.StockTransfer, document, item, StockMovementLeg.Source, null, Now, Actor),
                new StockMovement(destinationWarehouse, Product, StockMovementType.TransferIn, quantity, Now,
                    StockMovementSourceType.StockTransfer, document, item, StockMovementLeg.Destination, null, Now, Actor)
            ];
        }

        public async ValueTask DisposeAsync()
        {
            await using var db = CreateDb();
            await db.Database.ExecuteSqlAsync($"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE FROM [notification].[OutboxMessages] WHERE [CreatedBy] = {Actor};
                DELETE FROM [system].[AuditLogs] WHERE [ResourceId] = {Product};
                DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] = {Actor};
                DELETE FROM [inventory].[StockMovements] WHERE [ProductId] = {Product};
                DELETE FROM [inventory].[StockBalances] WHERE [ProductId] = {Product};
                DELETE FROM [inventory].[Warehouses] WHERE [Id] IN ({Warehouse}, {OtherWarehouse});
                DELETE FROM [catalog].[Products] WHERE [Id] = {Product};
                DELETE FROM [catalog].[Categories] WHERE [Id] = {Category};
                DELETE FROM [catalog].[UnitsOfMeasure] WHERE [Id] = {Unit};
                COMMIT;
                """, CancellationToken.None);
        }
    }
}
