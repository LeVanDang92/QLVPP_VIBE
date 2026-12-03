using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PurchaseDraftSql_ConcurrentCreatesShareOnlyTheSameIntent(bool replay)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var firstCommand = new PurchaseOrderChange(fixture.Buyer.Id, "po-concurrent", null, Guid.NewGuid(), null, PurchaseInput(seed, fixture));
        var secondCommand = replay ? firstCommand : firstCommand with { Key = Guid.NewGuid() };
        var gate = new LifecycleCommitGate();
        await using var first = fixture.Db(gate);
        await using var second = fixture.Db();
        await using var observer = fixture.Db();
        var winner = PurchaseHandler(first).WriteAsync(firstCommand, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = PurchaseHandler(second).WriteAsync(secondCommand, Token);
        try { await ObserveWriteLockAsync(observer, session, rival); }
        finally { gate.Resume.TrySetResult(); }
        var results = await Task.WhenAll(winner, rival).WaitAsync(TimeSpan.FromSeconds(18), Token);
        Assert.All(results, result => Assert.Equal(201, result.Status));
        var orders = results.Select(result => Assert.IsType<PurchaseOrderDetail>(result.Detail).Header).ToArray();
        Assert.Equal(replay, orders[0].Id == orders[1].Id);
        Assert.Equal(replay, orders[0].Number == orders[1].Number);
        Assert.Equal(replay ? 1 : 2, await observer.Set<PurchaseAllocation>().CountAsync(row => row.RequisitionItemId == seed.Demand1, Token));
        Assert.Equal(replay ? 1 : 2, await observer.Set<IdempotencyRecord>().CountAsync(row =>
            row.UserId == fixture.Buyer.Id && row.Operation == "purchase-order.create", Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PurchaseDraftSql_CancellationAndDraftSerializeWithoutTurningDraftIntoDependency(bool draftFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var command = new PurchaseOrderChange(fixture.Buyer.Id, "po-demand-race", null, Guid.NewGuid(), null, PurchaseInput(seed, fixture));
        var gate = new LifecycleCommitGate();
        await using var draft = draftFirst ? fixture.Db(gate) : fixture.Db();
        await using var cancellation = draftFirst ? fixture.Db() : fixture.Db(gate);
        await using var observer = fixture.Db();
        Task<PurchaseOrderResult> purchase;
        Task<bool> cancel;
        if (draftFirst)
        {
            purchase = PurchaseHandler(draft).WriteAsync(command, Token);
            var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
            cancel = CancelFixtureAsync(cancellation, seed.Requisition, fixture.Buyer.Id);
            try { await ObserveWriteLockAsync(observer, session, cancel); }
            finally { gate.Resume.TrySetResult(); }
        }
        else
        {
            cancel = CancelFixtureAsync(cancellation, seed.Requisition, fixture.Buyer.Id);
            var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
            purchase = PurchaseHandler(draft).WriteAsync(command, Token);
            try { await ObserveWriteLockAsync(observer, session, purchase); }
            finally { gate.Resume.TrySetResult(); }
        }
        Assert.True(await cancel.WaitAsync(TimeSpan.FromSeconds(18), Token));
        var outcome = await purchase.WaitAsync(TimeSpan.FromSeconds(18), Token);
        Assert.Equal(draftFirst ? (201, null) : (409, "PO_DEMAND_INELIGIBLE"), (outcome.Status, outcome.Code));
        Assert.Equal(RequisitionStatus.Cancelled, (await observer.Set<Requisition>().SingleAsync(row => row.Id == seed.Requisition, Token)).Status);
        Assert.Equal(draftFirst ? 1 : 0,
            await observer.Set<PurchaseAllocation>().CountAsync(row => row.RequisitionItemId == seed.Demand1, Token));
        Assert.True(await RequisitionCancellationBoundary.SupportsReservationsAsync(observer, Token));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PurchaseDraftSql_FlushFailureRollsBackCounterAggregateAuditAndReplay(int flush)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var command = new PurchaseOrderChange(fixture.Buyer.Id, "po-rollback", null, Guid.NewGuid(), null, PurchaseInput(seed, fixture));
        await using var observer = fixture.Db();
        var counter = await PurchaseCounterAsync(observer);
        await using (var failing = fixture.Db(new FailAfterSave(flush)))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PurchaseHandler(failing).WriteAsync(command, Token));
            Assert.Equal(FailAfterSave.Message, error.Message);
        }
        Assert.Equal(counter, await PurchaseCounterAsync(observer));
        Assert.False(await observer.Set<PurchaseOrder>().AnyAsync(row => row.SupplierId == fixture.Supplier, Token));
        Assert.False(await observer.Set<PurchaseAllocation>().AnyAsync(row => row.RequisitionItemId == seed.Demand1, Token));
        Assert.False(await observer.AuditLogs.AnyAsync(row => row.ActorId == fixture.Buyer.Id && row.Action == "purchase-order.create", Token));
        Assert.False(await observer.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == fixture.Buyer.Id && row.Operation == "purchase-order.create", Token));
        Assert.Equal(201, (await PurchaseHandler(observer).WriteAsync(command, Token)).Status);
        Assert.Equal(counter + 1, await PurchaseCounterAsync(observer));
    }

    [Fact]
    public async Task PurchaseDraftSql_EnforcesPairCountersAndRequiredForeignKeys()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        await using var db = fixture.Db();
        var written = await PurchaseHandler(db).WriteAsync(new(fixture.Buyer.Id, "po-constraints", null, Guid.NewGuid(), null,
            PurchaseInput(seed, fixture)), Token);
        var line = Assert.Single(Assert.IsType<PurchaseOrderDetail>(written.Detail).Items);
        var link = Assert.Single(line.Allocations ?? []);
        var duplicate = await Assert.ThrowsAsync<SqlException>(async () => await db.Database.ExecuteSqlAsync($"""
            INSERT procurement.PurchaseAllocations(Id,PurchaseOrderItemId,RequisitionItemId,Quantity,ReceivedQuantity,CancelledQuantity,CreatedAt)
            VALUES(NEWID(),{line.Id},{seed.Demand1},1,0,0,{Now})
            """, Token));
        Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
        var badId = Guid.NewGuid();
        FormattableString[] impossible =
        [
            $"UPDATE procurement.PurchaseAllocations SET Quantity=0 WHERE Id={link.Id}",
            $"UPDATE procurement.PurchaseAllocations SET ReceivedQuantity=-1 WHERE Id={link.Id}",
            $"UPDATE procurement.PurchaseAllocations SET CancelledQuantity=-1 WHERE Id={link.Id}",
            $"UPDATE procurement.PurchaseAllocations SET ReceivedQuantity=1,CancelledQuantity=1 WHERE Id={link.Id}",
            $"UPDATE procurement.PurchaseAllocations SET RequisitionItemId={badId} WHERE Id={link.Id}",
            $"UPDATE procurement.PurchaseAllocations SET PurchaseOrderItemId={badId} WHERE Id={link.Id}",
            $"DELETE procurement.RequisitionItems WHERE Id={seed.Demand1}",
            $"DELETE procurement.PurchaseOrderItems WHERE Id={line.Id}"
        ];
        foreach (var statement in impossible)
        {
            var error = await Assert.ThrowsAsync<SqlException>(async () => await db.Database.ExecuteSqlAsync(statement, Token));
            Assert.Equal(547, error.Number);
        }
        var saved = await db.Set<PurchaseAllocation>().AsNoTracking().SingleAsync(row => row.Id == link.Id, Token);
        Assert.Equal((1.5m, 0m, 0m), (saved.Quantity, saved.ReceivedQuantity, saved.CancelledQuantity));
    }

    private static async Task<bool> CancelFixtureAsync(OfficeSupplyDbContext db, Guid id, Guid actor)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, Token);
        var requisition = await RequisitionWriteLocks.ById(db, id).SingleAsync(Token);
        if (!await RequisitionCancellationBoundary.CanCancelAsync(db, id, Token)) return false;
        db.Add(requisition.Cancel(actor, "Cancellation race fixture", Now));
        await db.SaveChangesAsync(Token);
        await tx.CommitAsync(Token);
        return true;
    }

    [Fact]
    public async Task PurchaseDraftSql_ConcurrentReallocationRejectsTheStaleChildIntent()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        await using var initializer = fixture.Db();
        var created = await PurchaseHandler(initializer).WriteAsync(
            new(fixture.Buyer.Id, "po-reallocation", null, Guid.NewGuid(), null, input), Token);
        var order = Assert.IsType<PurchaseOrderDetail>(created.Detail);
        var first = input with
        {
            Items = [input.Items[0] with { Allocations = [new(seed.Demand1, 1m), new(seed.AlternateDemand, 0.5m)] }]
        };
        var second = input with
        {
            Items = [input.Items[0] with { Allocations = [new(seed.Demand1, 0.5m), new(seed.AlternateDemand, 1m)] }]
        };
        var gate = new LifecycleCommitGate();
        await using var fresh = fixture.Db(gate);
        await using var stale = fixture.Db();
        await using var observer = fixture.Db();
        var command = new PurchaseOrderChange(fixture.Buyer.Id, "po-reallocation", order.Header.Id, null,
            Convert.FromBase64String(order.Header.Version), first);
        var winner = PurchaseHandler(fresh).WriteAsync(command, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = PurchaseHandler(stale).WriteAsync(command with { Draft = second }, Token);
        try { await ObserveWriteLockAsync(observer, session, rival); }
        finally { gate.Resume.TrySetResult(); }
        var completed = await Task.WhenAll(winner, rival).WaitAsync(TimeSpan.FromSeconds(18), Token);
        Assert.Equal(200, completed[0].Status);
        Assert.Equal(412, completed[1].Status);
        var line = Assert.Single(order.Items);
        var committed = await observer.Set<PurchaseAllocation>().Where(row => row.PurchaseOrderItemId == line.Id).ToArrayAsync(Token);
        Assert.Equal(1m, Assert.Single(committed, row => row.RequisitionItemId == seed.Demand1).Quantity);
        Assert.Equal(0.5m, Assert.Single(committed, row => row.RequisitionItemId == seed.AlternateDemand).Quantity);
    }

    private static async Task<long> PurchaseCounterAsync(OfficeSupplyDbContext db) =>
        await db.Database.SqlQueryRaw<long>("""
            SELECT [LastNumber] AS [Value] FROM [system].[DocumentCounters] WHERE [DocumentType]=N'PO' AND [Period]='204201'
            """).SingleOrDefaultAsync(Token);
}

