using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Outbox;
using OfficeSupply.Persistence.Procurement;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SupplierPriceConcurrent_BlocksFirstAndLaterPricesAndReplaysOnlyOnce(bool existing, bool replay)
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true);
        var initial = PriceCommand(fixture);
        if (existing) Assert.Equal(201, (await CreatePriceAsync(fixture, initial)).Status);
        var command = existing ? initial with
        {
            IdempotencyKey = Guid.NewGuid(),
            EffectiveFrom = ValidThrough.AddDays(2),
            UnitPrice = 33m
        } : initial;
        var gate = new LifecycleCommitGate();
        await using var holder = fixture.Db(gate);
        await using var other = fixture.Db();
        await using var observer = fixture.Db();
        var winning = PriceStore(holder).CreateAsync(command, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = PriceStore(other).CreateAsync(replay ? command : command with
        {
            IdempotencyKey = Guid.NewGuid(),
            UnitPrice = 44m
        }, Token);
        try { await ObserveWriteLockAsync(observer, session, rival); }
        finally { gate.Resume.TrySetResult(); }
        var first = await winning.WaitAsync(TimeSpan.FromSeconds(15), Token);
        var second = await rival.WaitAsync(TimeSpan.FromSeconds(15), Token);
        Assert.Equal(201, first.Status);
        Assert.Equal(replay ? (201, null) : (409, "PRICE_PERIOD_CONFLICT"), (second.Status, second.Code));
        if (replay) Assert.Equal(first.Data?.Id, second.Data?.Id);
        var periods = await observer.Set<SupplierProductPrice>().Where(row => row.SupplierId == fixture.Supplier && row.ProductId == fixture.Product)
            .OrderBy(row => row.EffectiveFrom).ToArrayAsync(Token);
        Assert.Equal(existing ? 2 : 1, periods.Length);
        Assert.Equal(command.UnitPrice, periods[^1].UnitPrice);
        Assert.Null(periods[^1].EffectiveTo);
        if (existing) Assert.Equal(periods[1].EffectiveFrom, periods[0].EffectiveTo);
        Assert.Equal(periods.Length, await observer.AuditLogs.CountAsync(row =>
            row.ActorId == fixture.Buyer.Id && row.Action == "supplier-price.create", Token));
        Assert.Equal(periods.Length, await observer.Set<IdempotencyRecord>().CountAsync(row =>
            row.UserId == fixture.Buyer.Id && row.Operation == "supplier-price.create", Token));
        Assert.True(await RequisitionCancellationBoundary.SupportsReservationsAsync(observer, Token));
    }

    [Fact]
    public async Task SupplierPriceConcurrent_DifferentKeysCommitIndependentPeriods()
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true);
        var first = PriceCommand(fixture);
        var second = PriceCommand(fixture) with { SupplierId = fixture.OtherSupplier, UnitPrice = 5m };
        var writes = await Task.WhenAll(CreatePriceAsync(fixture, first), CreatePriceAsync(fixture, second));
        Assert.All(writes, row => Assert.Equal(201, row.Status));
        Assert.NotEqual(writes[0].Data?.Id, writes[1].Data?.Id);
        await using var db = fixture.Db();
        var rows = await db.Set<SupplierProductPrice>().Where(row => row.ProductId == fixture.Product).ToArrayAsync(Token);
        Assert.Equal(2, rows.Length);
        Assert.Contains(rows, row => row.SupplierId == first.SupplierId && row.UnitPrice == first.UnitPrice && row.EffectiveTo == null);
        Assert.Contains(rows, row => row.SupplierId == second.SupplierId && row.UnitPrice == second.UnitPrice && row.EffectiveTo == null);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task SupplierPriceFailure_AfterClosureInsertOrReplayFlushRollsBackAllEffects(int flush)
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true);
        var initial = PriceCommand(fixture);
        var first = Assert.IsType<SupplierPriceData>((await CreatePriceAsync(fixture, initial)).Data);
        var replacement = PriceCommand(fixture) with { EffectiveFrom = ValidThrough.AddDays(1), UnitPrice = 51m };
        await using (var failing = fixture.Db(new FailAfterSave(flush)))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PriceStore(failing).CreateAsync(replacement, Token));
            Assert.Equal(FailAfterSave.Message, error.Message);
        }
        await using var observer = fixture.Db();
        var period = await observer.Set<SupplierProductPrice>().SingleAsync(row => row.SupplierId == fixture.Supplier, Token);
        Assert.Equal(first.Id, period.Id);
        Assert.Equal(first.UnitPrice, period.UnitPrice);
        Assert.Null(period.EffectiveTo);
        Assert.Empty(await observer.Set<OutboxMessage>().Where(row => row.CreatedBy == fixture.Buyer.Id).ToArrayAsync(Token));
        Assert.Equal(1, await observer.AuditLogs.CountAsync(row => row.ActorId == fixture.Buyer.Id && row.Action == "supplier-price.create", Token));
        Assert.Equal(1, await observer.Set<IdempotencyRecord>().CountAsync(row =>
            row.UserId == fixture.Buyer.Id && row.Operation == "supplier-price.create", Token));
        Assert.Equal(201, (await CreatePriceAsync(fixture, replacement)).Status);
    }

    [Fact]
    public async Task SupplierPriceDeadlock_RetryReadsTheCommittedReplacementBeforeReturningConflict()
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true);
        var command = PriceCommand(fixture);
        var gate = new PriceDeadlockGate(fixture.OtherSupplier);
        await using var victim = fixture.Db(gate);
        await using var blocker = fixture.Db();
        await using var observer = fixture.Db();
        await using var transaction = await blocker.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, Token);
        await blocker.Database.ExecuteSqlAsync($"""
            SELECT Id FROM [supplier].[Suppliers] WITH (XLOCK,HOLDLOCK,ROWLOCK) WHERE Id={fixture.OtherSupplier};
            """, Token);
        var attempt = PriceStore(victim).CreateAsync(command, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var key = new SupplierPriceKey(command.SupplierId, command.ProductId, "VND");
        var rival = SupplierPriceStore.LockPriceKey(blocker, key).CountAsync(Token);
        try { await ObserveWriteLockAsync(observer, session, rival); }
        finally { gate.Resume.TrySetResult(); }
        Assert.Equal(0, await rival.WaitAsync(TimeSpan.FromSeconds(15), Token));
        var committed = new SupplierProductPrice(command.SupplierId, command.ProductId, null, 91m, "VND",
            command.EffectiveFrom, Now, fixture.Buyer.Id);
        blocker.Add(committed);
        await blocker.SaveChangesAsync(Token);
        await transaction.CommitAsync(Token);
        var outcome = await attempt.WaitAsync(TimeSpan.FromSeconds(15), Token);
        Assert.Equal(1205, gate.SqlError);
        Assert.Equal((409, "PRICE_PERIOD_CONFLICT"), (outcome.Status, outcome.Code));
        Assert.Equal(committed.Id, (await observer.Set<SupplierProductPrice>().SingleAsync(row => row.SupplierId == fixture.Supplier, Token)).Id);
        Assert.False(await observer.AuditLogs.AnyAsync(row => row.ActorId == fixture.Buyer.Id && row.Action == "supplier-price.create", Token));
        Assert.False(await observer.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == fixture.Buyer.Id, Token));
    }

    private sealed class PriceDeadlockGate(Guid supplier) : DbTransactionInterceptor
    {
        internal TaskCompletionSource<int> Session { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int? SqlError { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            var connection = Assert.IsType<SqlConnection>(transaction.Connection);
            await using var command = connection.CreateCommand();
            command.Transaction = Assert.IsType<SqlTransaction>(transaction);
            command.CommandText = "SET DEADLOCK_PRIORITY LOW;";
            await command.ExecuteNonQueryAsync(cancellationToken);
            if (!Session.TrySetResult(connection.ServerProcessId)) return result;
            await Resume.Task.WaitAsync(TimeSpan.FromSeconds(22), cancellationToken);
            command.Parameters.Add(new SqlParameter("@id", supplier));
            command.CommandText = "SELECT Id FROM [supplier].[Suppliers] WITH (UPDLOCK,ROWLOCK) WHERE Id=@id;";
            try { await command.ExecuteScalarAsync(cancellationToken); }
            catch (SqlException error) { SqlError = error.Number; throw; }
            return result;
        }
    }
}
