using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Numbering;
using OfficeSupply.Persistence.Outbox;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class OutboxSqlTests
{
    private const string Operation = "outbox-sql-test";
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 0, 0, TimeSpan.FromHours(7));
    private static readonly TestData Data = new("Yêu cầu đã được ghi nhận");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Schema_OnSqlServer_EnforcesKeyColumnIndexesAndConstraints()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await OpenAsync(scope.ServiceProvider);
        var keys = await db.Database.SqlQueryRaw<string>("""
            SELECT CONCAT(i.name, ':', ic.key_ordinal, ':', c.name, ':', i.is_unique) AS [Value]
            FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = i.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(N'[notification].[OutboxMessages]') AND ic.key_ordinal > 0
            """).ToArrayAsync(Token);
        Assert.Equal(new[] { "IX_OutboxMessages_Status_NextAttemptAt:1:Status:0", "IX_OutboxMessages_Status_NextAttemptAt:2:NextAttemptAt:0",
            "PK_OutboxMessages:1:Id:1", "UX_OutboxMessages_EventKey:1:EventKey:1" }, keys.Order(StringComparer.Ordinal));
        var columns = await db.Database.SqlQueryRaw<string>("""
            SELECT CONCAT(c.name, ':', TYPE_NAME(c.user_type_id), ':', c.max_length, ':', c.is_nullable) AS [Value]
            FROM sys.columns c WHERE c.object_id = OBJECT_ID(N'[notification].[OutboxMessages]')
            """).ToArrayAsync(Token);
        Assert.Equal(new[] { "Attempts:int:4:0", "CreatedAt:datetimeoffset:10:0", "CreatedBy:uniqueidentifier:16:1",
            "EventKey:nvarchar:400:0", "Id:uniqueidentifier:16:0", "LastError:nvarchar:2000:1", "LeaseId:uniqueidentifier:16:1",
            "LeaseUntil:datetimeoffset:10:1", "NextAttemptAt:datetimeoffset:10:0", "Payload:nvarchar:-1:0",
            "SentAt:datetimeoffset:10:1", "Status:nvarchar:64:0", "Type:nvarchar:200:0" }, columns.Order(StringComparer.Ordinal));

        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        var key = Key(NewEvent());
        Assert.Equal(1, await InsertRawAsync(db, key));
        await ExpectSqlErrorAsync(2601, () => InsertRawAsync(db, key.ToUpperInvariant()));
        await ExpectSqlErrorAsync(547, () => InsertRawAsync(db, Key(NewEvent()), status: "pending"));
        await ExpectSqlErrorAsync(547, () => InsertRawAsync(db, Key(NewEvent()), attempts: -1));
        await ExpectSqlErrorAsync(547, () => InsertRawAsync(db, Key(NewEvent()), payload: "not-json"));
        await ExpectSqlErrorAsync(515, () => InsertRawAsync(db, Key(NewEvent()), payload: null));
        foreach (var status in new[] { "Processing", "Sent", "DeadLetter" })
        {
            Assert.Equal(1, await InsertRawAsync(db, Key(NewEvent()), status: status));
        }
    }

    [Fact]
    public async Task Stage_WithExplicitTransaction_SavesWithInitialStateAndUtcTimestamps()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await OpenAsync(scope.ServiceProvider);
        var writer = scope.ServiceProvider.GetRequiredService<IOutboxWriter>();
        var message = NewEvent() with { ActorId = Guid.NewGuid(), OccurredAt = Now.AddMinutes(-5) };
        Assert.Throws<InvalidOperationException>(() => writer.Stage(message, Data, Token));
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        Assert.Throws<OperationCanceledException>(() => writer.Stage(message, Data, new CancellationToken(true)));
        writer.Stage(message, Data, Token);
        Assert.Null(await FindAsync(db, message));
        await db.SaveChangesAsync(Token);
        var stored = Assert.IsType<OutboxMessage>(await FindAsync(db, message));
        Assert.Equal(7, stored.Id.Version);
        Assert.Equal(message.Type, stored.Type);
        Assert.Equal(message.ActorId, stored.CreatedBy);
        Assert.Equal(OutboxStatus.Pending, stored.Status);
        Assert.Equal(0, stored.Attempts);
        Assert.Equal(Now, stored.NextAttemptAt);
        Assert.Equal(Now, stored.CreatedAt);
        Assert.Equal(TimeSpan.Zero, stored.NextAttemptAt.Offset);
        Assert.Equal(TimeSpan.Zero, stored.CreatedAt.Offset);
        Assert.Null(stored.LeaseUntil);
        Assert.Null(stored.LeaseId);
        Assert.Null(stored.SentAt);
        Assert.Null(stored.LastError);
        var payload = Assert.IsType<OutboxPayload<TestData>>(
            JsonSerializer.Deserialize<OutboxPayload<TestData>>(stored.Payload, JsonSerializerOptions.Web));
        Assert.Equal(message.OccurredAt, payload.OccurredAt);
        Assert.Equal(TimeSpan.Zero, payload.OccurredAt.Offset);
        Assert.Equal(message.RecipientUserId, payload.RecipientUserId);
        Assert.Equal(Data, payload.Data);
        await transaction.RollbackAsync(Token);
        Assert.Null(await FindAsync(db, message));
    }

    [Fact]
    public async Task Commit_WithIdempotency_ReplaysOriginalWithoutProducingAnotherEvent()
    {
        await using var services = CreateServices();
        await using var reader = services.CreateAsyncScope();
        var db = await OpenAsync(reader.ServiceProvider);
        var fixture = new OperationFixture();
        try
        {
            Assert.Equal(201, await RunOperationAsync(Data, authorized: true));
            var committed = Assert.IsType<OutboxMessage>(await FindAsync(db, fixture.Event));
            await AssertEffectsAsync(db, fixture, expected: 1);
            Assert.Equal(201, await RunOperationAsync(Data, authorized: true));
            Assert.Equal(409, await RunOperationAsync(new TestData("different"), authorized: true));
            Assert.Equal(403, await RunOperationAsync(Data, authorized: false));
            Assert.Equal(committed.Id, (await FindAsync(db, fixture.Event))?.Id);
            await AssertEffectsAsync(db, fixture, expected: 1);
        }
        finally
        {
            await CleanFixtureAsync(db, fixture);
        }

        async Task<int> RunOperationAsync(TestData data, bool authorized)
        {
            if (!authorized)
            {
                return 403;
            }

            await using var scope = services.CreateAsyncScope();
            var operationDb = await OpenAsync(scope.ServiceProvider);
            await using var transaction = await operationDb.Database.BeginTransactionAsync(Token);
            var store = scope.ServiceProvider.GetRequiredService<IdempotencyStore>();
            await store.LockAsync(fixture.Actor, Operation, fixture.ReplayKey, Token);
            var prior = await store.FindActiveAsync(fixture.Actor, Operation, fixture.ReplayKey, Now, Token);
            var hash = IdempotencyStore.Hash(data);
            if (prior is not null)
            {
                return hash.SequenceEqual(prior.RequestHash) ? prior.StatusCode : 409;
            }

            await AddEffectsAsync(scope.ServiceProvider, operationDb, fixture, data);
            await operationDb.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
            return 201;
        }
    }

    [Fact]
    public async Task Rollback_AfterDurableOperationFails_RemovesAllStagedEffects()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await OpenAsync(scope.ServiceProvider);
        var fixture = new OperationFixture();
        var second = fixture.Event with { RecipientUserId = Guid.NewGuid() };
        await using (await db.Database.BeginTransactionAsync(Token))
        {
            await AddEffectsAsync(scope.ServiceProvider, db, fixture, Data);
            scope.ServiceProvider.GetRequiredService<IOutboxWriter>().Stage(second, Data, Token);
            await db.SaveChangesAsync(Token);
            Assert.NotNull(await FindAsync(db, fixture.Event));
            Assert.NotNull(await FindAsync(db, second));
            await ExpectSqlErrorAsync(2627, () => db.Database.ExecuteSqlAsync($"""
                INSERT INTO [system].[DocumentCounters] ([DocumentType], [Period], [LastNumber], [CreatedAt])
                VALUES ({fixture.CounterType}, '202611', 1, {Now.ToUniversalTime()});
                """, Token));
        }

        Assert.Null(await FindAsync(db, fixture.Event));
        Assert.Null(await FindAsync(db, second));
        await AssertEffectsAsync(db, fixture, expected: 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_DuplicateKey_RollsBackBusinessAuditAndReplay(bool differentPayload)
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await OpenAsync(scope.ServiceProvider);
        var fixture = new OperationFixture();
        var original = Assert.IsType<Guid>(await PersistEventAsync(services, fixture.Event));
        try
        {
            await using (await db.Database.BeginTransactionAsync(Token))
            {
                await AddEffectsAsync(scope.ServiceProvider, db, fixture,
                    differentPayload ? new TestData("Different immutable content") : Data);
                var failure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));
                Assert.Equal(2601, Assert.IsType<SqlException>(failure.InnerException).Number);
            }

            Assert.Equal(original, (await FindAsync(db, fixture.Event))?.Id);
            await AssertEffectsAsync(db, fixture, expected: 0);
        }
        finally
        {
            await CleanFixtureAsync(db, fixture);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Commit_ConcurrentInserts_ProducesExactExpectedOutcomes(bool sameKey)
    {
        await using var services = CreateServices();
        await using var reader = services.CreateAsyncScope();
        var db = await OpenAsync(reader.ServiceProvider);
        var message = NewEvent();
        var messages = Enumerable.Range(0, 16).Select(_ => sameKey ? message : message with { OccurrenceId = Guid.NewGuid() }).ToArray();
        try
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var operations = messages.Select(async item =>
            {
                await gate.Task.WaitAsync(Token);
                return await PersistEventAsync(services, item);
            }).ToArray();
            gate.SetResult();
            var results = await Task.WhenAll(operations);
            var successes = results.OfType<Guid>().ToArray();
            Assert.Equal(sameKey ? 1 : 16, successes.Length);
            Assert.Equal(successes.Length, successes.Distinct().Count());
            var committedKeys = messages.Select(Key).Distinct(StringComparer.Ordinal).ToArray();
            Assert.Equal(successes.Length, await db.Set<OutboxMessage>().CountAsync(row => committedKeys.Contains(row.EventKey), Token));
        }
        finally
        {
            foreach (var item in messages.Distinct())
            {
                await RemoveEventAsync(db, item);
            }
        }
    }

    [Fact]
    public async Task Commit_CompetingInsertAfterRollback_PersistsTheWaitingEvent()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await OpenAsync(scope.ServiceProvider);
        var message = NewEvent();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            scope.ServiceProvider.GetRequiredService<IOutboxWriter>().Stage(message, Data, Token);
            await db.SaveChangesAsync(Token);
            var first = Assert.IsType<OutboxMessage>(await FindAsync(db, message));
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var competitor = PersistEventAsync(services, message, ready);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            var delay = Task.Delay(250, Token);
            var completed = await Task.WhenAny(competitor, delay);
            await transaction.RollbackAsync(Token);
            var second = Assert.IsType<Guid>(await competitor);
            Assert.Same(delay, completed);
            Assert.NotEqual(first.Id, second);
            Assert.Equal(second, (await FindAsync(db, message))?.Id);
        }
        finally
        {
            await RemoveEventAsync(db, message);
        }
    }

    [Fact]
    public async Task Commit_RepeatedOccurrencesAndRecipients_PersistSeparateMessages()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await OpenAsync(scope.ServiceProvider);
        var first = NewEvent();
        var events = new[] { first, first with { OccurrenceId = Guid.NewGuid() }, first with { RecipientUserId = Guid.NewGuid() } };
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        foreach (var item in events)
        {
            scope.ServiceProvider.GetRequiredService<IOutboxWriter>().Stage(item, Data, Token);
        }

        await db.SaveChangesAsync(Token);
        foreach (var item in events)
        {
            Assert.NotNull(await FindAsync(db, item));
        }
    }

    [Fact]
    public async Task Commit_DeadlockAfterFlush_RetriesWithOneLogicalEvent()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await OpenAsync(scope.ServiceProvider);
        var fixture = new OperationFixture();
        var blockerActor = Guid.NewGuid();
        const string blockerOperation = "outbox-deadlock-test";
        var firstHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        try
        {
            var store = scope.ServiceProvider.GetRequiredService<IdempotencyStore>();
            foreach (var key in new[] { "first", "second" })
            {
                store.Record(blockerActor, blockerOperation, key, IdempotencyStore.Hash(key), 200, key, null, Now);
            }

            await db.SaveChangesAsync(Token);
            var reverse = AcquireLocksInReverseAsync();
            var operation = SqlDeadlockRetry.RunAsync(db, async () =>
            {
                attempts++;
                await using var transaction = await db.Database.BeginTransactionAsync(Token);
                await db.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY LOW;", Token);
                await AddEffectsAsync(scope.ServiceProvider, db, fixture, Data);
                await db.SaveChangesAsync(Token);
                await UpdateBlockerAsync(db, "first");
                firstHeld.TrySetResult();
                await secondHeld.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
                await UpdateBlockerAsync(db, "second");
                await transaction.CommitAsync(Token);
                return true;
            }, Token);

            await Task.WhenAll(reverse, operation);
            Assert.Equal(2, attempts);
            Assert.NotNull(await FindAsync(db, fixture.Event));
            await AssertEffectsAsync(db, fixture, expected: 1);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY NORMAL;", CancellationToken.None);
            await CleanFixtureAsync(db, fixture);
            await RemoveReplayAsync(db, blockerActor, blockerOperation);
        }

        async Task AcquireLocksInReverseAsync()
        {
            await using var blockerScope = services.CreateAsyncScope();
            var blockerDb = await OpenAsync(blockerScope.ServiceProvider);
            await using var transaction = await blockerDb.Database.BeginTransactionAsync(Token);
            await UpdateBlockerAsync(blockerDb, "second");
            secondHeld.SetResult();
            await firstHeld.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            await UpdateBlockerAsync(blockerDb, "first");
            await transaction.CommitAsync(Token);
        }

        Task<int> UpdateBlockerAsync(OfficeSupplyDbContext database, string key) => database.Database.ExecuteSqlAsync($"""
            UPDATE [system].[IdempotencyRecords] WITH (ROWLOCK) SET [StatusCode] = [StatusCode] + 1
            WHERE [UserId] = {blockerActor} AND [Operation] = {blockerOperation} AND [Key] = {key};
            """, Token);
    }

    private static ServiceProvider CreateServices()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires VPP_VIBE_TEST_DB.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(connection).InitialCatalog);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connection
        }).Build();
        return new ServiceCollection().AddSingleton<IConfiguration>(configuration)
            .AddSingleton<TimeProvider>(new FixedClock()).AddPersistence().BuildServiceProvider();
    }

    private static async Task<OfficeSupplyDbContext> OpenAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<OfficeSupplyDbContext>();
        await db.Database.OpenConnectionAsync(Token);
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        return db;
    }

    private static OutboxEvent NewEvent() => new("test.recorded", 1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Now);

    private static string Key(OutboxEvent message) => OutboxContent.Create(message, Data).EventKey;

    private static Task<OutboxMessage?> FindAsync(OfficeSupplyDbContext db, OutboxEvent message) =>
        db.Set<OutboxMessage>().AsNoTracking().SingleOrDefaultAsync(row => row.EventKey == Key(message), Token);

    private static async Task<Guid?> PersistEventAsync(ServiceProvider services, OutboxEvent message, TaskCompletionSource? ready = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = await OpenAsync(scope.ServiceProvider);
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        scope.ServiceProvider.GetRequiredService<IOutboxWriter>().Stage(message, Data, Token);
        ready?.SetResult();
        try
        {
            await db.SaveChangesAsync(Token);
            var id = db.ChangeTracker.Entries<OutboxMessage>().Single().Entity.Id;
            await transaction.CommitAsync(Token);
            return id;
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 })
        {
            return null;
        }
    }

    private static async Task AddEffectsAsync(IServiceProvider services, OfficeSupplyDbContext db, OperationFixture fixture, TestData data)
    {
        var sequence = await new SqlDocumentNumberGenerator(db, new FixedClock()).AllocateSequenceAsync(fixture.CounterType,
            "202611", null, Token);
        db.AuditLogs.Add(new AuditLog
        {
            Action = Operation,
            ResourceType = "TestFixture",
            ResourceId = fixture.Event.ResourceId,
            OccurredAt = Now.ToUniversalTime(),
            CorrelationId = fixture.ReplayKey
        });
        services.GetRequiredService<IOutboxWriter>().Stage(fixture.Event, data, Token);
        services.GetRequiredService<IdempotencyStore>().Record(fixture.Actor, Operation, fixture.ReplayKey,
            IdempotencyStore.Hash(data), 201, sequence, fixture.Event.ResourceId, Now);
    }

    private static async Task AssertEffectsAsync(OfficeSupplyDbContext db, OperationFixture fixture, int expected)
    {
        var counter = await db.Set<DocumentCounter>().AsNoTracking().SingleOrDefaultAsync(row => row.DocumentType == fixture.CounterType, Token);
        Assert.Equal(expected, counter?.LastNumber ?? 0);
        Assert.Equal(expected, await db.AuditLogs.CountAsync(row => row.ResourceId == fixture.Event.ResourceId, Token));
        Assert.Equal(expected, await db.Set<IdempotencyRecord>().CountAsync(row => row.UserId == fixture.Actor && row.Operation == Operation, Token));
    }

    private static async Task CleanFixtureAsync(OfficeSupplyDbContext db, OperationFixture fixture)
    {
        await RemoveEventAsync(db, fixture.Event);
        await RemoveReplayAsync(db, fixture.Actor, Operation);
        await db.Database.ExecuteSqlAsync($"DELETE FROM [system].[AuditLogs] WHERE [ResourceId] = {fixture.Event.ResourceId}", CancellationToken.None);
        await db.Database.ExecuteSqlAsync($"DELETE FROM [system].[DocumentCounters] WHERE [DocumentType] = {fixture.CounterType}", CancellationToken.None);
    }

    private static Task<int> RemoveEventAsync(OfficeSupplyDbContext db, OutboxEvent message) => db.Database.ExecuteSqlAsync(
        $"DELETE FROM [notification].[OutboxMessages] WHERE [EventKey] = {Key(message)}", CancellationToken.None);

    private static Task<int> RemoveReplayAsync(OfficeSupplyDbContext db, Guid actor, string operation) => db.Database.ExecuteSqlAsync(
        $"DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] = {actor} AND [Operation] = {operation}", CancellationToken.None);

    private static Task<int> InsertRawAsync(OfficeSupplyDbContext db, string key, string status = "Pending", int attempts = 0, string? payload = "{}") =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO [notification].[OutboxMessages] ([Id], [EventKey], [Type], [Payload], [Status], [Attempts], [NextAttemptAt], [CreatedAt])
            VALUES ({Guid.CreateVersion7()}, {key}, N'test.recorded', {payload}, {status}, {attempts}, {Now.ToUniversalTime()}, {Now.ToUniversalTime()});
            """, Token);

    private static async Task ExpectSqlErrorAsync(int number, Func<Task> action) =>
        Assert.Equal(number, (await Assert.ThrowsAsync<SqlException>(action)).Number);

    private sealed class OperationFixture
    {
        internal OutboxEvent Event { get; } = NewEvent();
        internal Guid Actor { get; } = Guid.NewGuid();
        internal string ReplayKey { get; } = Guid.NewGuid().ToString("D");
        internal string CounterType { get; } = $"TEST{Guid.NewGuid():N}".ToUpperInvariant();
    }

    private sealed record TestData(string Label);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
