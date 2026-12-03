using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Application.DocumentNumbering;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Numbering;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class DocumentNumberSqlTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CounterSchema_OnSqlServer_EnforcesCompositeKeyTypesAndConstraints()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await GetDatabaseAsync(scope.ServiceProvider);
        var period = await GetUnusedPeriodAsync(db);
        var key = DocumentNumber.PeriodKey(period);
        var shape = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value]
            FROM sys.columns c
            WHERE c.object_id = OBJECT_ID(N'[system].[DocumentCounters]') AND (
                (c.name = 'DocumentType' AND TYPE_NAME(c.user_type_id) = 'nvarchar' AND c.max_length = 100 AND c.is_nullable = 0) OR
                (c.name = 'Period' AND TYPE_NAME(c.user_type_id) = 'char' AND c.max_length = 6 AND c.is_nullable = 0) OR
                (c.name = 'LastNumber' AND TYPE_NAME(c.user_type_id) = 'bigint' AND c.is_nullable = 0) OR
                (c.name = 'RowVersion' AND TYPE_NAME(c.user_type_id) = 'timestamp' AND c.is_nullable = 0) OR
                (c.name = 'CreatedAt' AND TYPE_NAME(c.user_type_id) = 'datetimeoffset' AND c.is_nullable = 0) OR
                (c.name = 'UpdatedAt' AND TYPE_NAME(c.user_type_id) = 'datetimeoffset' AND c.is_nullable = 1) OR
                (c.name IN ('CreatedBy', 'UpdatedBy') AND TYPE_NAME(c.user_type_id) = 'uniqueidentifier' AND c.is_nullable = 1))
            """).SingleAsync(Token);
        Assert.Equal(8, shape);
        var keys = await db.Database.SqlQueryRaw<string>("""
            SELECT COL_NAME(ic.object_id, ic.column_id) AS [Value]
            FROM sys.indexes i JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
            WHERE i.object_id = OBJECT_ID(N'[system].[DocumentCounters]') AND i.is_primary_key = 1 AND ic.key_ordinal > 0
            ORDER BY ic.key_ordinal
            """).ToArrayAsync(Token);
        Assert.Equal(["DocumentType", "Period"], keys);

        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        Assert.Equal(1, await InsertAsync(db, "REQ", key, 1));
        Assert.Equal(2627, (await Assert.ThrowsAsync<SqlException>(() => InsertAsync(db, "REQ", key, 2))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => InsertAsync(db, "REQ", "202613", 1))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => InsertAsync(db, "TEST", key, 0))).Number);
    }

    [Fact]
    public async Task GenerateAsync_WithoutOuterTransaction_RejectsAllocation()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var generator = scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => generator.GenerateAsync(DocumentType.Requisition,
            new DateOnly(2026, 11, 1), null, Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => generator.GenerateAsync((DocumentType)999,
            new DateOnly(2026, 11, 1), null, Token));
    }

    [Fact]
    public async Task GenerateAsync_MissingAndExistingCounter_AllocatesFiftyDistinctNumbersPerWave()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await GetDatabaseAsync(scope.ServiceProvider);
        var period = await GetUnusedPeriodAsync(db);
        var key = DocumentNumber.PeriodKey(period);
        try
        {
            for (var first = 1; first <= 51; first += 50)
            {
                var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var requests = Enumerable.Range(0, 50).Select(async _ =>
                {
                    await start.Task.WaitAsync(Token);
                    return await AllocateAndCommitAsync(services, period);
                }).ToArray();
                start.SetResult();
                var numbers = await Task.WhenAll(requests);
                var expected = Enumerable.Range(first, 50).Select(sequence =>
                    DocumentNumber.Format(DocumentType.Requisition, period, sequence));
                Assert.Equal(expected, numbers.Order(StringComparer.Ordinal));
                Assert.Equal(first + 49L, (await CounterAsync(db, "REQ", key))?.LastNumber);
            }
        }
        finally
        {
            await RemoveCounterAsync(db, "REQ", key);
        }
    }

    [Fact]
    public async Task GenerateAsync_AuditAndOtherWrites_ShareRollbackAndCommit()
    {
        var createdAt = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new FixedClock(createdAt);
        await using var services = CreateServices(clock);
        await using var scope = services.CreateAsyncScope();
        var db = await GetDatabaseAsync(scope.ServiceProvider);
        var period = await GetUnusedPeriodAsync(db);
        var key = DocumentNumber.PeriodKey(period);
        var generator = scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>();
        var idempotency = scope.ServiceProvider.GetRequiredService<IdempotencyStore>();
        var actor = Guid.NewGuid();
        var operation = "document-number-sql-test";
        var requestKey = Guid.NewGuid().ToString("D");
        var expected = DocumentNumber.Format(DocumentType.Requisition, period, 1);
        try
        {
            await using (await db.Database.BeginTransactionAsync(Token))
            {
                var number = await generator.GenerateAsync(DocumentType.Requisition, period, actor, Token);
                Assert.Equal(expected, number);
                idempotency.Record(actor, operation, requestKey, IdempotencyStore.Hash(period), 201, number, null, createdAt);
                await db.SaveChangesAsync(Token);
                await Assert.ThrowsAsync<SqlException>(() => InsertAsync(db, "REQ", key, 2));
            }

            db.ChangeTracker.Clear();
            Assert.Null(await CounterAsync(db, "REQ", key));
            Assert.Null(await idempotency.FindActiveAsync(actor, operation, requestKey, createdAt, Token));
            Assert.Equal(expected, await AllocateAndCommitAsync(services, period, actor));
            var committed = Assert.IsType<DocumentCounter>(await CounterAsync(db, "REQ", key));
            Assert.Equal(createdAt, committed.CreatedAt);
            Assert.Equal(actor, committed.CreatedBy);
            Assert.Null(committed.UpdatedAt);
            Assert.Null(committed.UpdatedBy);

            clock.Now = createdAt.AddMinutes(1);
            var editor = Guid.NewGuid();
            await using (await db.Database.BeginTransactionAsync(Token))
            {
                Assert.Equal(DocumentNumber.Format(DocumentType.Requisition, period, 2),
                    await generator.GenerateAsync(DocumentType.Requisition, period, editor, Token));
            }

            Assert.Equal(committed.RowVersion, (await CounterAsync(db, "REQ", key))?.RowVersion);
            await using (var transaction = await db.Database.BeginTransactionAsync(Token))
            {
                var number = await generator.GenerateAsync(DocumentType.Requisition, period, editor, Token);
                Assert.Equal(DocumentNumber.Format(DocumentType.Requisition, period, 2), number);
                idempotency.Record(actor, operation, requestKey, IdempotencyStore.Hash(period), 201, number, null, clock.Now);
                await db.SaveChangesAsync(Token);
                await transaction.CommitAsync(Token);
            }

            db.ChangeTracker.Clear();
            var replay = Assert.IsType<IdempotencyRecord>(await idempotency.FindActiveAsync(actor, operation, requestKey, clock.Now, Token));
            Assert.Equal(DocumentNumber.Format(DocumentType.Requisition, period, 2),
                System.Text.Json.JsonSerializer.Deserialize<string>(replay.ResponseJson ?? "null"));
            var updated = Assert.IsType<DocumentCounter>(await CounterAsync(db, "REQ", key));
            Assert.Equal(2, updated.LastNumber);
            Assert.Equal(createdAt, updated.CreatedAt);
            Assert.Equal(actor, updated.CreatedBy);
            Assert.Equal(clock.Now, updated.UpdatedAt);
            Assert.Equal(editor, updated.UpdatedBy);
            Assert.Equal(8, updated.RowVersion.Length);
            Assert.False(committed.RowVersion.SequenceEqual(updated.RowVersion));
        }
        finally
        {
            await RemoveCounterAsync(db, "REQ", key);
            await RemoveIdempotencyAsync(db, actor, operation);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GenerateAsync_CompetingAllocation_WaitsForOuterTransaction(bool existing, bool commit)
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await GetDatabaseAsync(scope.ServiceProvider);
        var period = await GetUnusedPeriodAsync(db);
        var key = DocumentNumber.PeriodKey(period);
        try
        {
            if (existing)
            {
                await AllocateAndCommitAsync(services, period);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            await scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>()
                .GenerateAsync(DocumentType.Requisition, period, null, Token);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var competing = AllocateAndCommitAsync(services, period, ready: ready);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            var timeout = Task.Delay(250, Token);
            var first = await Task.WhenAny(competing, timeout);
            if (commit)
            {
                await transaction.CommitAsync(Token);
            }
            else
            {
                await transaction.RollbackAsync(Token);
            }

            var expectedSequence = 1 + (existing ? 1 : 0) + (commit ? 1 : 0);
            var result = await competing;
            Assert.Same(timeout, first);
            Assert.Equal(DocumentNumber.Format(DocumentType.Requisition, period, expectedSequence), result);
            Assert.Equal(expectedSequence, (await CounterAsync(db, "REQ", key))?.LastNumber);
        }
        finally
        {
            await RemoveCounterAsync(db, "REQ", key);
        }
    }

    [Fact]
    public async Task GenerateAsync_MonthsAndSyntheticTypes_KeepCountersIndependent()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await GetDatabaseAsync(scope.ServiceProvider);
        var november = await GetUnusedPeriodAsync(db);
        var december = november.AddMonths(1);
        var january = december.AddMonths(1);
        var keys = new[] { november, december, january }.Select(DocumentNumber.PeriodKey).ToArray();
        var syntheticType = $"TEST{Guid.NewGuid():N}".ToUpperInvariant();
        try
        {
            var allocations = await Task.WhenAll(
                AllocateAndCommitAsync(services, november), AllocateAndCommitAsync(services, december),
                AllocateAndCommitAsync(services, january), AllocateSyntheticAsync());
            Assert.All(allocations, number => Assert.EndsWith("-000001", number));
            Assert.Equal(4, allocations.Distinct().Count());
            Assert.EndsWith("-000002", await AllocateAndCommitAsync(services, november));
            Assert.Equal(1, (await CounterAsync(db, syntheticType, keys[0]))?.LastNumber);
            Assert.Equal(1, (await CounterAsync(db, "REQ", keys[1]))?.LastNumber);
            Assert.Equal(1, (await CounterAsync(db, "REQ", keys[2]))?.LastNumber);
        }
        finally
        {
            foreach (var key in keys)
            {
                await RemoveCounterAsync(db, "REQ", key);
            }
            await RemoveCounterAsync(db, syntheticType, keys[0]);
        }

        async Task<string> AllocateSyntheticAsync()
        {
            await using var syntheticScope = services.CreateAsyncScope();
            var syntheticDb = await GetDatabaseAsync(syntheticScope.ServiceProvider);
            await using var transaction = await syntheticDb.Database.BeginTransactionAsync(Token);
            var generator = (SqlDocumentNumberGenerator)syntheticScope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>();
            var number = await generator.AllocateSequenceAsync(syntheticType, keys[0], null, Token);
            await transaction.CommitAsync(Token);
            return FormattableString.Invariant($"{syntheticType}-{keys[0]}-{number:D6}");
        }
    }

    [Fact]
    public async Task GenerateAsync_BigintLimit_FailsWithoutChangingCounter()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await GetDatabaseAsync(scope.ServiceProvider);
        var period = await GetUnusedPeriodAsync(db);
        var key = DocumentNumber.PeriodKey(period);
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        Assert.Equal(1, await InsertAsync(db, "REQ", key, long.MaxValue - 1));
        var generator = scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>();
        Assert.Equal(DocumentNumber.Format(DocumentType.Requisition, period, long.MaxValue),
            await generator.GenerateAsync(DocumentType.Requisition, period, null, Token));
        var before = Assert.IsType<DocumentCounter>(await CounterAsync(db, "REQ", key));
        await Assert.ThrowsAsync<OverflowException>(() => generator.GenerateAsync(DocumentType.Requisition, period, null, Token));
        var after = Assert.IsType<DocumentCounter>(await CounterAsync(db, "REQ", key));
        Assert.Equal(long.MaxValue, after.LastNumber);
        Assert.Equal(before.RowVersion, after.RowVersion);
    }

    [Fact]
    public async Task GenerateAsync_DeadlockAfterAllocation_RetriesOwningTransactionFromStart()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var db = await GetDatabaseAsync(scope.ServiceProvider);
        var period = await GetUnusedPeriodAsync(db);
        var key = DocumentNumber.PeriodKey(period);
        var actor = Guid.NewGuid();
        const string operation = "numbering-deadlock-test";
        var firstHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        try
        {
            var idempotency = scope.ServiceProvider.GetRequiredService<IdempotencyStore>();
            foreach (var lockKey in new[] { "first", "second" })
            {
                idempotency.Record(actor, operation, lockKey, IdempotencyStore.Hash(lockKey), 200, lockKey,
                    null, TimeProvider.System.GetUtcNow());
            }

            await db.SaveChangesAsync(Token);
            var other = AcquireLocksInReverseAsync();
            var owning = SqlDeadlockRetry.RunAsync(db, async () =>
            {
                attempts++;
                await using var transaction = await db.Database.BeginTransactionAsync(Token);
                await db.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY LOW;", Token);
                var number = await scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>()
                    .GenerateAsync(DocumentType.Requisition, period, null, Token);
                await UpdateFixtureAsync(db, "first");
                firstHeld.TrySetResult();
                await secondHeld.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
                await UpdateFixtureAsync(db, "second");
                await transaction.CommitAsync(Token);
                return number;
            }, Token);
            await Task.WhenAll(other, owning);
            Assert.Equal(2, attempts);
            Assert.EndsWith("-000001", await owning);
            Assert.Equal(1, (await CounterAsync(db, "REQ", key))?.LastNumber);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY NORMAL;", CancellationToken.None);
            await RemoveCounterAsync(db, "REQ", key);
            await RemoveIdempotencyAsync(db, actor, operation);
        }

        async Task AcquireLocksInReverseAsync()
        {
            await using var otherScope = services.CreateAsyncScope();
            var otherDb = await GetDatabaseAsync(otherScope.ServiceProvider);
            await using var transaction = await otherDb.Database.BeginTransactionAsync(Token);
            await UpdateFixtureAsync(otherDb, "second");
            secondHeld.SetResult();
            await firstHeld.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            await UpdateFixtureAsync(otherDb, "first");
            await transaction.CommitAsync(Token);
        }

        Task<int> UpdateFixtureAsync(OfficeSupplyDbContext database, string lockKey) => database.Database.ExecuteSqlAsync($"""
            UPDATE [system].[IdempotencyRecords] WITH (ROWLOCK)
            SET [StatusCode] = [StatusCode] + 1 WHERE [UserId] = {actor} AND [Operation] = {operation} AND [Key] = {lockKey};
            """, Token);
    }

    private static ServiceProvider CreateServices(TimeProvider? clock = null)
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires VPP_VIBE_TEST_DB.");
        var settings = new SqlConnectionStringBuilder(connection);
        Assert.Equal("VPP_VIBE_TEST_DB", settings.InitialCatalog);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connection
        }).Build();
        return new ServiceCollection().AddSingleton<IConfiguration>(configuration)
            .AddSingleton(clock ?? TimeProvider.System).AddPersistence().BuildServiceProvider();
    }

    private static async Task<OfficeSupplyDbContext> GetDatabaseAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<OfficeSupplyDbContext>();
        await db.Database.OpenConnectionAsync(Token);
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        return db;
    }

    private static async Task<DateOnly> GetUnusedPeriodAsync(OfficeSupplyDbContext db)
    {
        var used = (await db.Set<DocumentCounter>().AsNoTracking().Where(counter => counter.DocumentType == "REQ")
            .Select(counter => counter.Period).ToListAsync(Token)).ToHashSet(StringComparer.Ordinal);
        var year = Enumerable.Range(3000, 6000).First(candidate => !new[] { "11", "12" }.Any(month =>
                used.Contains(candidate.ToString(CultureInfo.InvariantCulture) + month)) &&
            !used.Contains((candidate + 1).ToString(CultureInfo.InvariantCulture) + "01"));
        return new DateOnly(year, 11, 1);
    }

    private static async Task<string> AllocateAndCommitAsync(ServiceProvider services, DateOnly period, Guid? actor = null,
        TaskCompletionSource? ready = null)
    {
        await using var scope = services.CreateAsyncScope();
        var db = await GetDatabaseAsync(scope.ServiceProvider);
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        ready?.SetResult();
        var number = await scope.ServiceProvider.GetRequiredService<IDocumentNumberGenerator>()
            .GenerateAsync(DocumentType.Requisition, period, actor, Token);
        await transaction.CommitAsync(Token);
        return number;
    }

    private static Task<DocumentCounter?> CounterAsync(OfficeSupplyDbContext db, string prefix, string period) =>
        db.Set<DocumentCounter>().AsNoTracking().SingleOrDefaultAsync(counter =>
            counter.DocumentType == prefix && counter.Period == period, Token);

    private static Task<int> InsertAsync(OfficeSupplyDbContext db, string prefix, string period, long value) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO [system].[DocumentCounters] ([DocumentType], [Period], [LastNumber], [CreatedAt])
            VALUES ({prefix}, {period}, {value}, SYSUTCDATETIME());
            """, Token);

    private static Task<int> RemoveCounterAsync(OfficeSupplyDbContext db, string prefix, string period) =>
        db.Database.ExecuteSqlAsync($"""
            DELETE FROM [system].[DocumentCounters] WHERE [DocumentType] = {prefix} AND [Period] = {period};
            """, CancellationToken.None);

    private static Task<int> RemoveIdempotencyAsync(OfficeSupplyDbContext db, Guid actor, string operation) =>
        db.Database.ExecuteSqlAsync($"""
            DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] = {actor} AND [Operation] = {operation};
            """, CancellationToken.None);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
