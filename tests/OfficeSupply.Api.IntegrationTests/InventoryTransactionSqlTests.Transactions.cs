using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Inventory;
using OfficeSupply.Persistence.Outbox;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class InventoryTransactionSqlTests
{
    [Fact]
    public async Task Post_ConcurrentDurableSourceOnDifferentKeys_RejectsAndRollsBackLosingDelta()
    {
        await using var fixture = await Fixture.CreateAsync();
        await PostAsync([fixture.Movement(fixture.Warehouse, 4m), fixture.Movement(fixture.OtherWarehouse, 3m)]);
        var line = Guid.NewGuid();
        var source = Guid.NewGuid();
        var winner = fixture.Movement(fixture.Warehouse, 1.125m, line: line, source: source);
        var loser = fixture.Movement(fixture.OtherWarehouse, 2m, line: line, source: source);
        await using var first = CreateDb();
        await using var second = CreateDb();
        await using var observer = CreateDb();
        var secondStaged = NewSessionSignal();
        var allowWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var transaction = await first.Database.BeginTransactionAsync(Token);
        await Engine(first).StageAsync([winner], Token);
        var rival = SqlInventoryPosting.RunAsync(second, async () =>
        {
            await using var other = await second.Database.BeginTransactionAsync(Token);
            await Engine(second).StageAsync([loser], Token);
            secondStaged.SetResult(Session(second));
            await allowWrite.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            await second.SaveChangesAsync(Token);
            await other.CommitAsync(Token);
            return true;
        }, Token);

        var waiting = await secondStaged.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await first.SaveChangesAsync(Token);
        allowWrite.SetResult();
        var observed = await WaitForBlockAsync(observer, rival, waiting, Session(first));
        await transaction.CommitAsync(Token);
        var conflict = await Assert.ThrowsAsync<InventoryPostingException>(() => rival);
        Assert.Equal(InventoryPostingException.SourceConflict, conflict.Code);
        Assert.Equal(2601, Assert.IsType<SqlException>(conflict.InnerException?.GetBaseException()).Number);
        Assert.True(observed);
        Assert.False(second.ChangeTracker.HasChanges());
        await CheckAsync(fixture, fixture.Warehouse, 5.125m, movementCount: 2);
        await CheckAsync(fixture, fixture.OtherWarehouse, 3m, movementCount: 1);
    }

    [Theory]
    [InlineData("staged")]
    [InlineData("flushed")]
    [InlineData("outbox")]
    [InlineData("audit")]
    [InlineData("idempotency")]
    public async Task Post_OwnerFailure_RollsBackProjectionLedgerAndEffects(string failurePoint)
    {
        await using var fixture = await Fixture.CreateAsync();
        await PostAsync([fixture.Movement(fixture.Warehouse, 4m)]);
        await using var db = CreateDb();
        var attempt = 0;
        var replay = Guid.NewGuid();
        var outgoing = fixture.Movement(fixture.Warehouse, -1.125m);
        var incoming = fixture.Movement(fixture.OtherWarehouse, 1.125m);
        var message = new OutboxEvent("test.inventory", 1, fixture.Product, Guid.NewGuid(), fixture.Actor, Now, fixture.Actor);
        var posting = SqlInventoryPosting.RunAsync(db, async () =>
        {
            attempt++;
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            await Engine(db).StageAsync([outgoing, incoming], Token);
            var balances = db.ChangeTracker.Entries<StockBalance>().ToArray();
            Assert.Single(balances, row => row.State == EntityState.Added);
            Assert.Single(balances, row => row.State == EntityState.Modified);
            Assert.Equal(2, db.ChangeTracker.Entries<StockMovement>()
                .Count(row => row.State == EntityState.Added));
            var outbox = new SqlOutboxWriter(db, new FixtureClock());
            outbox.Stage(message, new { outcome = "fixture" }, Token);
            db.AuditLogs.Add(new AuditLog
            {
                Action = "test.inventory",
                ResourceType = "StockPostingFixture",
                ResourceId = fixture.Product,
                OccurredAt = Now,
                CorrelationId = replay.ToString("D")
            });
            new IdempotencyStore(db).Record(fixture.Actor, "test.inventory", replay.ToString("D"),
                IdempotencyStore.Hash(replay), 200, new { ok = true }, fixture.Product, Now);
            if (failurePoint == "staged") throw new FixtureFailure();

            await db.SaveChangesAsync(Token);
            if (failurePoint == "flushed") throw new FixtureFailure();

            switch (failurePoint)
            {
                case "outbox":
                    outbox.Stage(message, new { outcome = "fixture" }, Token);
                    break;
                case "audit":
                    db.AuditLogs.Add(new AuditLog
                    {
                        ActorId = Guid.NewGuid(),
                        Action = "test.inventory",
                        ResourceType = "StockPostingFixture",
                        ResourceId = fixture.Product,
                        OccurredAt = Now,
                        CorrelationId = replay.ToString("D")
                    });
                    break;
                case "idempotency":
                    db.ChangeTracker.Entries<IdempotencyRecord>().Single().State = EntityState.Detached;
                    new IdempotencyStore(db).Record(fixture.Actor, "test.inventory", replay.ToString("D"),
                        IdempotencyStore.Hash(replay), 200, new { ok = true }, fixture.Product, Now);
                    break;
            }
            await db.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
            return true;
        }, Token);

        if (failurePoint is "outbox" or "audit" or "idempotency")
        {
            var failure = await Assert.ThrowsAsync<DbUpdateException>(() => posting);
            var expectedNumber = failurePoint switch
            {
                "outbox" => 2601,
                "audit" => 547,
                _ => 2627
            };
            Assert.Equal(expectedNumber, Assert.IsType<SqlException>(failure.GetBaseException()).Number);
        }
        else
        {
            await Assert.ThrowsAsync<FixtureFailure>(() => posting);
        }
        Assert.Equal(1, attempt);
        Assert.False(db.ChangeTracker.HasChanges());
        await CheckAsync(fixture, fixture.Warehouse, 4m, movementCount: 1);
        await CheckAsync(fixture, fixture.OtherWarehouse, 0m, movementCount: 0, missing: true);
        await using var observer = CreateDb();
        Assert.False(await observer.AuditLogs.AnyAsync(row => row.ResourceId == fixture.Product, Token));
        Assert.False(await observer.Set<OutboxMessage>().AnyAsync(row => row.CreatedBy == fixture.Actor, Token));
        Assert.False(await observer.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == fixture.Actor, Token));
    }

    [Fact]
    public async Task Post_CommittedReplayRequiresSameKeyContentAndAuthorization()
    {
        await using var fixture = await Fixture.CreateAsync();
        var line = Guid.NewGuid();
        var source = Guid.NewGuid();
        var movement = fixture.Movement(fixture.Warehouse, 2.125m, line: line, source: source);
        var sameContent = fixture.Movement(fixture.Warehouse, 2.125m, line: line, source: source);
        var differentContent = fixture.Movement(fixture.Warehouse, 3m, line: line, source: source);
        var key = Guid.NewGuid();
        var attempts = 0;
        Assert.True(await OwnAsync(movement, key));
        // The owner discards the original response and recovers the committed outcome on retry.
        Assert.False(await OwnAsync(sameContent, key));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => OwnAsync(sameContent, key, authorized: false));
        await RejectAsync("IDEMPOTENCY_CONFLICT", () => OwnAsync(differentContent, key));
        await RejectAsync(InventoryPostingException.SourceConflict, () => OwnAsync(sameContent, Guid.NewGuid()));
        await RejectAsync(InventoryPostingException.SourceConflict, () => OwnAsync(differentContent, Guid.NewGuid()));
        await using (var db = CreateDb())
            await db.Database.ExecuteSqlAsync($"""
                UPDATE [system].[IdempotencyRecords] SET [ExpiresAt] = {Now.AddSeconds(-1)}
                WHERE [UserId] = {fixture.Actor} AND [Operation] = N'test.inventory' AND [Key] = {key.ToString("D")}
                """, Token);
        await RejectAsync(InventoryPostingException.SourceConflict, () => OwnAsync(sameContent, key));
        Assert.Equal(7, attempts);
        await CheckAsync(fixture, fixture.Warehouse, 2.125m, movementCount: 1);

        async Task<bool> OwnAsync(StockMovement entry, Guid intent, bool authorized = true)
        {
            await using var db = CreateDb();
            return await SqlInventoryPosting.RunAsync(db, async () =>
            {
                attempts++;
                await using var transaction = await db.Database.BeginTransactionAsync(Token);
                if (!authorized) throw new UnauthorizedAccessException();

                var replay = new IdempotencyStore(db);
                var keyValue = intent.ToString("D");
                const string operation = "test.inventory";
                await replay.LockAsync(fixture.Actor, operation, keyValue, Token);
                var hash = IdempotencyStore.Hash(new
                {
                    entry.WarehouseId,
                    entry.ProductId,
                    entry.MovementType,
                    entry.QuantityDelta,
                    entry.SourceType,
                    entry.SourceId,
                    entry.SourceItemId,
                    entry.Leg,
                    entry.OccurredAt,
                    entry.ReversesMovementId
                });
                var cached = await replay.FindActiveAsync(fixture.Actor, operation, keyValue, Now, Token);
                if (cached is not null)
                {
                    if (!cached.RequestHash.SequenceEqual(hash))
                        throw new InventoryPostingException("IDEMPOTENCY_CONFLICT", "The key belongs to another intent.");
                    await transaction.CommitAsync(Token);
                    return false;
                }

                await Engine(db).StageAsync([entry], Token);
                replay.Record(fixture.Actor, operation, keyValue, hash, 200, new { movementId = entry.Id }, fixture.Product, Now);
                await db.SaveChangesAsync(Token);
                await transaction.CommitAsync(Token);
                return true;
            }, Token);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Post_SqlDeadlocks_RetryWholeTransactionAndRemainBounded(int forcedDeadlocks)
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = CreateDb();
        var replay = new IdempotencyStore(db);
        const string lockOperation = "test.inventory.lock";
        const string postingOperation = "test.inventory";
        foreach (var key in new[] { "first", "second" })
            replay.Record(fixture.Actor, lockOperation, key, IdempotencyStore.Hash(key), 200, key, null, Now);
        await db.SaveChangesAsync(Token);
        var movement = fixture.Movement(fixture.Warehouse, 1.125m);
        var intent = Guid.NewGuid().ToString("D");
        var attempts = 0;
        var blockers = new List<Task>();

        try
        {
            var execution = SqlInventoryPosting.RunAsync(db, async () =>
            {
                attempts++;
                await using var transaction = await db.Database.BeginTransactionAsync(Token);
                var force = attempts <= forcedDeadlocks;
                var firstHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var secondHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                if (force)
                {
                    await db.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY LOW;", Token);
                    blockers.Add(BlockerAsync(firstHeld, secondHeld));
                    await secondHeld.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
                }

                await Engine(db).StageAsync([movement], Token);
                replay.Record(fixture.Actor, postingOperation, intent, IdempotencyStore.Hash(intent), 200,
                    new { movementId = movement.Id }, fixture.Product, Now);
                await db.SaveChangesAsync(Token);
                if (force)
                {
                    await UpdateLockRowAsync(db, "first");
                    firstHeld.SetResult();
                    await UpdateLockRowAsync(db, "second");
                }

                await transaction.CommitAsync(Token);
                return true;
            }, Token);

            if (forcedDeadlocks == 3)
            {
                var failure = await Assert.ThrowsAsync<SqlException>(() => execution);
                Assert.Equal(1205, failure.Number);
            }
            else
            {
                Assert.True(await execution);
            }
        }
        finally
        {
            await Task.WhenAll(blockers);
            await db.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY NORMAL;", CancellationToken.None);
        }

        var succeeded = forcedDeadlocks == 1;
        Assert.Equal(succeeded ? 2 : 3, attempts);
        await CheckAsync(fixture, fixture.Warehouse, succeeded ? 1.125m : 0m, succeeded ? 1 : 0, missing: !succeeded);
        await using var observer = CreateDb();
        Assert.Equal(succeeded, await observer.Set<StockMovement>().AnyAsync(row => row.Id == movement.Id, Token));
        Assert.Equal(succeeded ? 1 : 0, await observer.Set<IdempotencyRecord>().CountAsync(row =>
            row.UserId == fixture.Actor && row.Operation == postingOperation && row.Key == intent, Token));

        async Task BlockerAsync(TaskCompletionSource firstHeld, TaskCompletionSource secondHeld)
        {
            await using var other = CreateDb();
            await using var transaction = await other.Database.BeginTransactionAsync(Token);
            await UpdateLockRowAsync(other, "second");
            secondHeld.SetResult();
            await firstHeld.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            await UpdateLockRowAsync(other, "first");
            await transaction.CommitAsync(Token);
        }

        Task<int> UpdateLockRowAsync(OfficeSupplyDbContext database, string key) => database.Database.ExecuteSqlAsync($"""
            UPDATE [system].[IdempotencyRecords] WITH (ROWLOCK) SET [StatusCode] = [StatusCode] + 1
            WHERE [UserId] = {fixture.Actor} AND [Operation] = {lockOperation} AND [Key] = {key};
            """, Token);
    }

    private sealed class FixtureFailure : Exception;
}
