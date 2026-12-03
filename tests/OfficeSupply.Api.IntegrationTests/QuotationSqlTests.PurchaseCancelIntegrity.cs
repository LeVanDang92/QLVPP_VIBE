using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Theory]
    [InlineData(1, null)]
    [InlineData(2, null)]
    [InlineData(null, "UPDATE [procurement].[PurchaseAllocations]")]
    [InlineData(null, "INSERT INTO [system].[AuditLogs]")]
    [InlineData(null, "INSERT INTO [system].[IdempotencyRecords]")]
    public async Task PurchaseCancelSql_PersistenceFailureRollsBackAllocationStateAuditReplayAndCoverage(int? flush, string? sql)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var target = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0], new(seed.Product2, 2m, seed.Quote2, null, [new(seed.Demand2, 2m)])]
        });
        var confirmed = await ConfirmForCancellationAsync(fixture, target);
        var command = CancellationFor(fixture, confirmed.Header);
        IInterceptor failure = flush is { } index ? new FailAfterSave(index) : new FailCancellationCommand(Assert.IsType<string>(sql));
        await using (var failing = fixture.Db(failure))
        {
            var error = await Record.ExceptionAsync(() => PurchaseHandler(failing).CancelAsync(command, Token));
            Assert.NotNull(error);
            Assert.Equal(flush.HasValue ? FailAfterSave.Message : FailCancellationCommand.Message, error.GetBaseException().Message);
        }
        await using var observer = fixture.Db();
        var order = await observer.Set<PurchaseOrder>().AsNoTracking().Include(row => row.Items).ThenInclude(row => row.Allocations)
            .SingleAsync(row => row.Id == target.Id, Token);
        Assert.Equal(PurchaseOrderStatus.Confirmed, order.Status);
        Assert.All(order.Items.SelectMany(row => row.Allocations), row => Assert.Equal(0m, row.CancelledQuantity));
        Assert.False(await observer.AuditLogs.AnyAsync(row => row.ResourceId == target.Id && row.Action == "purchase-order.cancel", Token));
        Assert.False(await observer.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == fixture.Buyer.Id && row.Operation == "purchase-order.cancel", Token));
        Assert.Equal((0m, 0m, 1.5m, 7.5m), await ReadCoverageAsync(observer, fixture, seed));
        Assert.Equal(200, (await PurchaseHandler(observer).CancelAsync(command, Token)).Status);
    }

    [Theory]
    [InlineData("PartiallyReceived")]
    [InlineData("Received")]
    [InlineData("Closed")]
    [InlineData("Cancelled")]
    public async Task PurchaseCancelSql_RejectsIneligibleLifecycleStates(string status)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var target = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        await ConfirmForCancellationAsync(fixture, target);
        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"UPDATE procurement.PurchaseOrders SET Status={status} WHERE Id={target.Id}", Token);
        var version = await db.Database.SqlQuery<byte[]>($"SELECT RowVersion AS [Value] FROM procurement.PurchaseOrders WHERE Id={target.Id}").SingleAsync(Token);
        var result = await PurchaseHandler(db).CancelAsync(CancellationFor(target) with { Version = version }, Token);
        Assert.Equal((409, "INVALID_STATE"), (result.Status, result.Code));
    }

    [Fact]
    public async Task PurchaseCancelSql_BlocksReceiptEvidenceAndUnrecognizedSchema()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var target = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var confirmed = await ConfirmForCancellationAsync(fixture, target);
        var command = CancellationFor(fixture, confirmed.Header);
        var allocation = Assert.Single(Assert.Single(confirmed.Items).Allocations ?? []);
        await using (var db = fixture.Db())
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE procurement.PurchaseAllocations SET ReceivedQuantity=0.001 WHERE Id={allocation.Id}", Token);
            var blocked = await PurchaseHandler(db).CancelAsync(command, Token);
            Assert.Equal((409, "PO_DOWNSTREAM_BLOCKED"), (blocked.Status, blocked.Code));
            await db.Database.ExecuteSqlAsync(
                $"UPDATE procurement.PurchaseAllocations SET ReceivedQuantity=0 WHERE Id={allocation.Id}", Token);
        }

        // An unexpected object in receipt's target schema must fail closed even with zero receipt counters.
        await using var schema = fixture.Db();
        await schema.Database.ExecuteSqlRawAsync("CREATE VIEW [inventory].[S58_UnexpectedReceiptSource] AS SELECT 1 AS [Marker]", Token);
        try
        {
            await using var cancel = fixture.Db();
            var blocked = await PurchaseHandler(cancel).CancelAsync(command, Token);
            Assert.Equal((409, "PO_DOWNSTREAM_BLOCKED"), (blocked.Status, blocked.Code));
        }
        finally
        {
            await schema.Database.ExecuteSqlRawAsync("DROP VIEW [inventory].[S58_UnexpectedReceiptSource]", Token);
        }
        Assert.Equal((0m, 0m, 1.5m, 7.5m), await ReadCoverageAsync(schema, fixture, seed));
        Assert.False(await schema.AuditLogs.AnyAsync(row => row.ResourceId == command.Id && row.Action == "purchase-order.cancel", Token));
    }

    [Fact]
    public async Task PurchaseCancelSql_RetriesAnActualDeadlockWithoutDuplicateEffects()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var target = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var confirmed = await ConfirmForCancellationAsync(fixture, target);
        var command = CancellationFor(fixture, confirmed.Header);
        var gate = new PriceDeadlockGate(fixture.OtherSupplier);
        await using var victim = fixture.Db(gate);
        await using var blocker = fixture.Db();
        await using var observer = fixture.Db();
        await using var transaction = await blocker.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, Token);
        await blocker.Database.ExecuteSqlAsync($"""
            SELECT Id FROM [supplier].[Suppliers] WITH (XLOCK,HOLDLOCK,ROWLOCK) WHERE Id={fixture.OtherSupplier};
            """, Token);
        var attempt = PurchaseHandler(victim).CancelAsync(command, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var competing = blocker.Database.SqlQuery<Guid>($"""
            SELECT Id AS [Value] FROM [procurement].[PurchaseOrders]
            WITH (UPDLOCK, ROWLOCK, INDEX(PK_PurchaseOrders)) WHERE Id={command.Id}
            """).SingleAsync(Token);
        try { await ObserveWriteLockAsync(observer, session, competing); }
        finally { gate.Resume.TrySetResult(); }
        Assert.Equal(command.Id, await competing.WaitAsync(TimeSpan.FromSeconds(15), Token));
        await transaction.CommitAsync(Token);
        Assert.Equal(200, (await attempt.WaitAsync(TimeSpan.FromSeconds(15), Token)).Status);
        Assert.Equal(1205, gate.SqlError);
        Assert.Equal(1, await observer.AuditLogs.CountAsync(row => row.ResourceId == command.Id && row.Action == "purchase-order.cancel", Token));
        Assert.Equal(1, await observer.Set<IdempotencyRecord>().CountAsync(row => row.UserId == fixture.Buyer.Id &&
            row.Operation == "purchase-order.cancel", Token));
        Assert.Equal((0m, 0m, 0m, 9m), await ReadCoverageAsync(observer, fixture, seed));
    }

    private sealed class FailCancellationCommand(string sql) : DbCommandInterceptor
    {
        internal const string Message = "Injected cancellation SQL batch failure";

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(sql, StringComparison.Ordinal)) throw new InvalidOperationException(Message);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(sql, StringComparison.Ordinal)) throw new InvalidOperationException(Message);
            return ValueTask.FromResult(result);
        }
    }
}
