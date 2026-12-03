using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseConfirmSql_ReservationAndConfirmationSeeTheWinningCoverage(bool reserveFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var confirm = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0] with { Quantity = 6.001m, Allocations = [new(seed.Demand1, 6.001m)] }]
        });
        var reserve = ReservationCommand(fixture, seed, 3m);
        await using var observer = fixture.Db();
        if (reserveFirst)
        {
            var (held, ordered) = await RacePurchaseAsync(fixture,
                db => ReservationStore(db).CreateAsync(reserve, Token), db => PurchaseHandler(db).ConfirmAsync(confirm, Token));
            Assert.Equal(201, held.Status);
            Assert.Equal((409, "ALLOCATION_EXCEEDED"), (ordered.Status, ordered.Code));
            Assert.Equal((0m, 3m, 0m, 6m), await ReadCoverageAsync(observer, fixture, seed));
        }
        else
        {
            var (ordered, held) = await RacePurchaseAsync(fixture,
                db => PurchaseHandler(db).ConfirmAsync(confirm, Token), db => ReservationStore(db).CreateAsync(reserve, Token));
            Assert.Equal(200, ordered.Status);
            Assert.Equal((409, "ALLOCATION_EXCEEDED"), (held.Status, held.Code));
            Assert.Equal((0m, 0m, 6.001m, 2.999m), await ReadCoverageAsync(observer, fixture, seed, "shortage"));
            var exact = await ReservationStore(observer).CreateAsync(reserve with { Quantity = 2.999m }, Token);
            Assert.Equal(201, exact.Status);
            Assert.Equal((0m, 2.999m, 6.001m, 0m), await ReadCoverageAsync(observer, fixture, seed, "covered"));
        }
        var stock = await observer.Set<StockBalance>().AsNoTracking()
            .SingleAsync(row => row.ProductId == seed.Product1 && row.WarehouseId == seed.Central, Token);
        Assert.Equal((25m, reserveFirst ? 3m : 2.999m), (stock.OnHand, stock.Reserved));
        var auditCount = await observer.AuditLogs.CountAsync(row => row.ResourceId == confirm.Id && row.Action == "purchase-order.confirm", Token);
        Assert.Equal(reserveFirst ? 0 : 1, auditCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseConfirmSql_CancellingDemandAndConfirmingPurchaseSerialize(bool confirmFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var confirm = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        await using var observer = fixture.Db();
        bool cancelled;
        PurchaseOrderResult ordered;
        if (confirmFirst)
            (ordered, cancelled) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).ConfirmAsync(confirm, Token),
                db => CancelFixtureAsync(db, seed.Requisition, fixture.Buyer.Id));
        else
            (cancelled, ordered) = await RacePurchaseAsync(fixture, db => CancelFixtureAsync(db, seed.Requisition, fixture.Buyer.Id),
                db => PurchaseHandler(db).ConfirmAsync(confirm, Token));
        Assert.Equal(!confirmFirst, cancelled);
        Assert.Equal(confirmFirst ? (200, null) : (409, "PO_DEMAND_INELIGIBLE"), (ordered.Status, ordered.Code));
        Assert.Equal(confirmFirst ? RequisitionStatus.Approved : RequisitionStatus.Cancelled,
            (await observer.Set<Requisition>().AsNoTracking().SingleAsync(row => row.Id == seed.Requisition, Token)).Status);
        Assert.Equal(confirmFirst ? PurchaseOrderStatus.Confirmed : PurchaseOrderStatus.Draft,
            (await observer.Set<PurchaseOrder>().AsNoTracking().SingleAsync(row => row.Id == confirm.Id, Token)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseConfirmSql_CompetingMultiDemandOrdersSerializeAndCanBothSucceedWithinCap(bool fits)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var first = await StageConfirmationAsync(fixture, input with
        {
            Items = [
                input.Items[0] with { Quantity = 6m, Allocations = [new(seed.Demand1, 4m), new(seed.AlternateDemand, 2m)] },
                new(seed.Product2, 3m, seed.Quote2, null, [new(seed.Demand2, 3m)])
            ]
        });
        var second = await StageConfirmationAsync(fixture, input with
        {
            Items = [
                new(seed.Product2, 4m, seed.Quote2, null, [new(seed.Demand2, 4m)]),
                input.Items[0] with
                {
                    Quantity = fits ? 9m : 9.001m,
                    Allocations = [new(seed.AlternateDemand, 4m), new(seed.Demand1, fits ? 5m : 5.001m)]
                }
            ]
        });
        var (winner, rival) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).ConfirmAsync(first, Token),
            db => PurchaseHandler(db).ConfirmAsync(second, Token));
        Assert.Equal(200, winner.Status);
        Assert.Equal(fits ? (200, null) : (409, "ALLOCATION_EXCEEDED"), (rival.Status, rival.Code));
        await using var observer = fixture.Db();
        Assert.Equal(fits ? (0m, 0m, 9m, 0m) : (0m, 0m, 4m, 5m), await ReadCoverageAsync(observer, fixture, seed));
        Assert.Equal(fits ? 2 : 1, await observer.AuditLogs.CountAsync(row => row.ActorId == fixture.Buyer.Id &&
            row.Action == "purchase-order.confirm", Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseConfirmSql_SameOrderReplayProducesOnlyOneTransition(bool replay)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var one = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var two = replay ? one : one with { Key = Guid.NewGuid() };
        var (winner, rival) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).ConfirmAsync(one, Token),
            db => PurchaseHandler(db).ConfirmAsync(two, Token));
        Assert.Equal(200, winner.Status);
        Assert.Equal(replay ? (200, null) : (412, "CONCURRENCY_CONFLICT"), (rival.Status, rival.Code));
        if (replay) Assert.Equal(winner.Detail?.Header.Version, rival.Detail?.Header.Version);
        await using var observer = fixture.Db();
        Assert.Equal(1, await observer.AuditLogs.CountAsync(row => row.ResourceId == one.Id && row.Action == "purchase-order.confirm", Token));
        Assert.Equal(1, await observer.Set<IdempotencyRecord>().CountAsync(row => row.UserId == fixture.Buyer.Id &&
            row.Operation == "purchase-order.confirm", Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseConfirmSql_EditAndConfirmationRejectTheStaleAggregate(bool confirmFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var confirm = await StageConfirmationAsync(fixture, input);
        var update = new PurchaseOrderChange(fixture.Buyer.Id, "race-edit", confirm.Id, null, confirm.Version,
            input with { Items = [input.Items[0] with { Allocations = [new(seed.AlternateDemand, 1.5m)] }] });
        PurchaseOrderResult edited;
        PurchaseOrderResult ordered;
        if (confirmFirst)
            (ordered, edited) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).ConfirmAsync(confirm, Token),
                db => PurchaseHandler(db).WriteAsync(update, Token));
        else
            (edited, ordered) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).WriteAsync(update, Token),
                db => PurchaseHandler(db).ConfirmAsync(confirm, Token));
        Assert.Equal(confirmFirst ? (200, 412) : (412, 200), (ordered.Status, edited.Status));
        await using var observer = fixture.Db();
        Assert.Equal(confirmFirst ? (0m, 0m, 1.5m, 7.5m) : (0m, 0m, 0m, 9m), await ReadCoverageAsync(observer, fixture, seed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseConfirmSql_ShortageReadsOnlyCommittedPurchaseCoverage(bool confirmFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var confirmation = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        PurchaseOrderResult written;
        (decimal Fulfilled, decimal Held, decimal Open, decimal Shortage) read;
        if (confirmFirst)
            (written, read) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).ConfirmAsync(confirmation, Token),
                db => ReadCoverageAsync(db, fixture, seed));
        else
            (read, written) = await RacePurchaseAsync(fixture, db => ReadCoverageAsync(db, fixture, seed),
                db => PurchaseHandler(db).ConfirmAsync(confirmation, Token));
        Assert.Equal(200, written.Status);
        Assert.Equal(confirmFirst ? (0m, 0m, 1.5m, 7.5m) : (0m, 0m, 0m, 9m), read);
    }

    private static async Task<(TWinner Winner, TRival Rival)> RacePurchaseAsync<TWinner, TRival>(Fixture fixture,
        Func<OfficeSupplyDbContext, Task<TWinner>> commitFirst, Func<OfficeSupplyDbContext, Task<TRival>> compete)
    {
        var gate = new LifecycleCommitGate();
        await using var first = fixture.Db(gate);
        await using var second = fixture.Db();
        await using var observer = fixture.Db();
        var winner = commitFirst(first);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = compete(second);
        try { await ObserveWriteLockAsync(observer, session, rival); }
        finally { gate.Resume.TrySetResult(); }
        await Task.WhenAll(winner, rival).WaitAsync(TimeSpan.FromSeconds(18), Token);
        return (await winner, await rival);
    }
}
