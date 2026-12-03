using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Inventory;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    [Fact]
    public async Task Create_ReplayAndDistinctIntents_KeepExactHeldQuantityAndAudit()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var command = fixture.Command(fixture.First, 3.125m);
        var first = await Reserve(db).CreateAsync(command, Token);
        Assert.Equal(201, first.Status);
        Assert.NotNull(first.Data);
        Assert.Equal((3.125m, 3.125m), (first.Data.Quantity, first.Data.ActiveHeld));
        Assert.Equal(8, Convert.FromBase64String(first.Data.Version).Length);
        Assert.Equal(first, await Reserve(db).CreateAsync(command with { Quantity = 3.1250m }, Token));
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await Reserve(db).CreateAsync(command with { Quantity = 3m }, Token)).Code);
        var extra = await Reserve(db).CreateAsync(fixture.Command(fixture.First, 4.875m), Token);
        Assert.Equal(201, extra.Status);
        Assert.NotEqual(first.Data.Id, extra.Data?.Id);
        Assert.Equal("ALLOCATION_EXCEEDED", (await Reserve(db).CreateAsync(fixture.Command(fixture.First, 2.001m), Token)).Code);
        Assert.Equal("INSUFFICIENT_STOCK", (await Reserve(db).CreateAsync(fixture.Command(fixture.Competing, 2.001m), Token)).Code);
        Assert.Equal("INSUFFICIENT_STOCK", (await Reserve(db).CreateAsync(fixture.Command(fixture.MissingStock, 1m), Token)).Code);
        Assert.False(await db.Set<StockBalance>().AnyAsync(row => row.ProductId == fixture.MissingStock.ProductId, Token));
        await fixture.CheckAsync(fixture.First, 10m, 8m, 2);
        Assert.Equal(2, await db.AuditLogs.CountAsync(row => row.ActorId == fixture.Buyer.Id, Token));
        Assert.Equal(2, await db.Set<IdempotencyRecord>().CountAsync(row => row.UserId == fixture.Buyer.Id, Token));
        Assert.Equal(0, await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM [notification].[OutboxMessages] WHERE [CreatedBy] = {fixture.Buyer.Id}
            """).SingleAsync(Token));
        Assert.Equal(RequisitionStatus.Approved, await db.Set<Requisition>().Where(row => row.Id == fixture.First.RequisitionId)
            .Select(row => row.Status).SingleAsync(Token));
    }

    [Fact]
    public async Task Create_DemandIncludesHistoricalReservationsFromAnotherWarehouse()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var line = fixture.First;
        var actor = fixture.Buyer.Id;
        await using (var transaction = await db.Database.BeginTransactionAsync(Token))
        {
            await new InventoryTransaction(db, new StockMovementStore(db), TimeProvider.System).StageAsync([
                new(fixture.InactiveCentral, line.ProductId, StockMovementType.Receipt, 7m, Now,
                    StockMovementSourceType.GoodsReceipt, Guid.NewGuid(), Guid.NewGuid(), StockMovementLeg.Single, null, Now, actor)
            ], Token);
            await db.SaveChangesAsync(Token);
            var balance = await StockBalanceWriteLocks.ByKeyAsync(db, fixture.InactiveCentral, line.ProductId, Token);
            Assert.NotNull(balance);
            balance.Reserve(7m, Now, actor);
            db.Add(new StockReservation(line.Id, fixture.InactiveCentral, 7m, Now, actor));
            await db.SaveChangesAsync(Token);
            await transaction.CommitAsync(Token);
        }

        Assert.Equal("ALLOCATION_EXCEEDED", (await Reserve(db).CreateAsync(fixture.Command(line, 3.001m), Token)).Code);
        Assert.Equal(201, (await Reserve(db).CreateAsync(fixture.Command(line, 3m), Token)).Status);
        var held = await db.Set<StockReservation>().Where(row => row.RequisitionItemId == line.Id)
            .Select(row => row.Quantity - row.ConsumedQuantity - row.ReleasedQuantity).SumAsync(Token);
        Assert.Equal(10m, held);
    }

    [Fact]
    public async Task Create_ExpiredReplayKey_CanRepresentANewBoundedIntent()
    {
        await using var fixture = await Fixture.CreateAsync();
        var command = fixture.Command(fixture.First, 3m);
        await using var first = fixture.Db();
        var original = await Reserve(first).CreateAsync(command, Token);
        Assert.Equal(201, original.Status);
        await first.Database.ExecuteSqlAsync($"""
            UPDATE [system].[IdempotencyRecords] SET ExpiresAt={DateTimeOffset.UnixEpoch} WHERE UserId={command.Actor}
            """, Token);
        await using var next = fixture.Db();
        var later = await Reserve(next).CreateAsync(command, Token);
        Assert.Equal(201, later.Status);
        Assert.NotEqual(original.Data?.Id, later.Data?.Id);
        await fixture.CheckAsync(fixture.First, 10m, 6m, 2);
    }

    [Theory]
    [InlineData("stock", "INSUFFICIENT_STOCK")]
    [InlineData("demand", "ALLOCATION_EXCEEDED")]
    [InlineData("same-key", null)]
    public async Task Create_CompetingTransactions_RespectStockDemandAndReplay(string scenario, string? code)
    {
        await using var fixture = await Fixture.CreateAsync(onHand: scenario == "demand" ? 20m : 10m);
        var gate = new CommitGate();
        await using var first = fixture.Db(gate);
        await using var second = fixture.Db();
        await using var observer = fixture.Db();
        await using var independent = fixture.Db();
        var command = fixture.Command(fixture.First, 7m);
        var winner = Reserve(first).CreateAsync(command, Token);
        var winnerSession = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rivalCommand = scenario switch
        {
            "stock" => fixture.Command(fixture.Competing, 7m),
            "demand" => fixture.Command(fixture.First, 7m),
            _ => command
        };
        var rival = Reserve(second).CreateAsync(rivalCommand, Token);
        Task<StockReservationResult>? independentTask = null;
        try
        {
            await AssertBlockedAsync(observer, winnerSession, rival);
            independentTask = Reserve(independent).CreateAsync(fixture.Command(fixture.Independent, 2m), Token);
            var separate = await independentTask.WaitAsync(TimeSpan.FromSeconds(6), Token);
            Assert.Equal(201, separate.Status);
        }
        catch (TimeoutException)
        {
            var waits = await observer.Database.SqlQueryRaw<string>("""
                SELECT CONCAT(r.session_id,N' blocked by ',r.blocking_session_id,N' ',r.wait_type,N' ',r.wait_resource,N' ',
                   SUBSTRING(t.text, r.statement_start_offset/2+1, 800)) AS [Value]
                FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t
                WHERE r.database_id=DB_ID() AND r.blocking_session_id<>0
                """).ToArrayAsync(Token);
            Assert.Fail($"Unrelated stock key waited on SQL locks. {string.Join(Environment.NewLine, waits)}");
        }
        finally
        {
            gate.Resume.TrySetResult();
            await Task.WhenAll(winner, rival, independentTask ?? winner);
        }

        Assert.Equal(201, (await winner).Status);
        if (code is null) Assert.Equal(await winner, await rival);
        else Assert.Equal((409, code), ((await rival).Status, (await rival).Code));
        await fixture.CheckAsync(fixture.First, scenario == "demand" ? 20m : 10m, 7m, 1);
        await fixture.CheckAsync(fixture.Independent, scenario == "demand" ? 20m : 10m, 2m, 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelAndFirstReservation_SerializeBothCommitOrders(bool cancelFirst)
    {
        await using var fixture = await Fixture.CreateAsync();
        var cancel = await fixture.CancelAsync();
        var reserve = fixture.Command(fixture.First, 2m);
        var gate = new CommitGate();
        await using var winnerDb = fixture.Db(gate);
        await using var rivalDb = fixture.Db();
        await using var observer = fixture.Db();
        Task<RequisitionResult>? cancelTask = null;
        Task<StockReservationResult>? reserveTask = null;
        if (cancelFirst) cancelTask = Requests(winnerDb).ChangeSubmissionAsync(cancel, Token);
        else reserveTask = Reserve(winnerDb).CreateAsync(reserve, Token);
        var winnerSession = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        cancelTask ??= Requests(rivalDb).ChangeSubmissionAsync(cancel, Token);
        reserveTask ??= Reserve(rivalDb).CreateAsync(reserve, Token);
        try
        {
            await AssertBlockedAsync(observer, winnerSession, cancelFirst ? reserveTask : cancelTask);
        }
        finally
        {
            gate.Resume.TrySetResult();
            await Task.WhenAll(cancelTask, reserveTask);
        }

        Assert.Equal(cancelFirst ? 200 : 409, (await cancelTask).Status);
        Assert.Equal(cancelFirst ? null : "REQUISITION_DOWNSTREAM_BLOCKED", (await cancelTask).Code);
        Assert.Equal(cancelFirst ? (409, "INVALID_STATE") : (201, null), ((await reserveTask).Status, (await reserveTask).Code));
        var status = await observer.Set<Requisition>().Where(row => row.Id == cancel.Id).Select(row => row.Status).SingleAsync(Token);
        Assert.Equal(cancelFirst ? RequisitionStatus.Cancelled : RequisitionStatus.Approved, status);
        await fixture.CheckAsync(fixture.First, 10m, cancelFirst ? 0m : 2m, cancelFirst ? 0 : 1);
    }

    [Fact]
    public async Task Cancel_FullyReleasedReservationOnAnotherLine_RemainsBlocked()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var secondLine = fixture.MissingStock;
        await db.Database.ExecuteSqlAsync($"""
            INSERT [inventory].[StockReservations] ([Id],[RequisitionItemId],[WarehouseId],[Quantity],[ConsumedQuantity],[ReleasedQuantity],[CreatedAt],[CreatedBy])
            VALUES ({Guid.NewGuid()},{secondLine.Id},{fixture.Warehouse},3,0,3,{Now},{fixture.Buyer.Id});
            """, Token);
        var cancel = await fixture.CancelAsync();
        Assert.Equal("REQUISITION_DOWNSTREAM_BLOCKED", (await Requests(db).ChangeSubmissionAsync(cancel, Token)).Code);
        await fixture.CheckAsync(fixture.First, 10m, 0m, 0);
    }

    [Theory]
    [InlineData("Quantity", 0)]
    [InlineData("ConsumedQuantity", -1)]
    [InlineData("ReleasedQuantity", -1)]
    [InlineData("ReleasedQuantity", 3)]
    public async Task Sql_InvalidReservationCounters_AreRejected(string field, int value)
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var result = await Reserve(db).CreateAsync(fixture.Command(fixture.First, 2m), Token);
        Assert.NotNull(result.Data);
        FormattableString update = field switch
        {
            "Quantity" => $"UPDATE [inventory].[StockReservations] SET [Quantity]={value} WHERE Id={result.Data.Id}",
            "ConsumedQuantity" => $"UPDATE [inventory].[StockReservations] SET [ConsumedQuantity]={value} WHERE Id={result.Data.Id}",
            _ => $"UPDATE [inventory].[StockReservations] SET [ReleasedQuantity]={value} WHERE Id={result.Data.Id}"
        };
        var failure = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(update, Token));
        Assert.Equal(547, failure.Number);
        Assert.Contains("CK_StockReservations_Quantities", failure.Message, StringComparison.Ordinal);
        await fixture.CheckAsync(fixture.First, 10m, 2m, 1);
    }

    private static async Task AssertBlockedAsync(OfficeSupplyDbContext observer, int blocker, Task rival)
    {
        var expires = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < expires && !rival.IsCompleted)
        {
            if (await observer.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests
                WHERE blocking_session_id={blocker} AND database_id=DB_ID() AND wait_type LIKE N'LCK_M_%'
                """).SingleAsync(Token) > 0)
                return;
            await Task.Delay(30, Token);
        }
        Assert.Fail("SQL Server did not observe a blocked competing request.");
    }

    private sealed class CommitGate : DbTransactionInterceptor
    {
        internal TaskCompletionSource<int> Session { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            var sql = Assert.IsType<SqlConnection>(transaction.Connection);
            if (Session.TrySetResult(sql.ServerProcessId))
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(24), cancellationToken);
            return result;
        }
    }
}
