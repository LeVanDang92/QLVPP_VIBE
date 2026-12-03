using System.Data;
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
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task PurchaseCancelSql_CompetingDraftChangesObserveTheWinningVersion(bool cancellationFirst, bool confirm)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var confirmation = await StageConfirmationAsync(fixture, input);
        var cancellation = CancellationFor(confirmation);
        var update = new PurchaseOrderChange(fixture.Buyer.Id, "s58-edit", confirmation.Id, null, confirmation.Version,
            input with { Items = [input.Items[0] with { Allocations = [new(seed.AlternateDemand, 1.5m)] }] });
        Task<PurchaseOrderResult> Competing(OfficeSupplyDbContext db) => confirm
            ? PurchaseHandler(db).ConfirmAsync(confirmation, Token)
            : PurchaseHandler(db).WriteAsync(update, Token);
        Task<PurchaseOrderResult> Cancel(OfficeSupplyDbContext db) => PurchaseHandler(db).CancelAsync(cancellation, Token);
        var (winner, loser) = cancellationFirst
            ? await RacePurchaseAsync(fixture, Cancel, Competing)
            : await RacePurchaseAsync(fixture, Competing, Cancel);
        Assert.Equal(200, winner.Status);
        Assert.Equal((412, "CONCURRENCY_CONFLICT"), (loser.Status, loser.Code));
        await using var observer = fixture.Db();
        var purchased = !cancellationFirst && confirm;
        Assert.Equal(purchased ? (0m, 0m, 1.5m, 7.5m) : (0m, 0m, 0m, 9m), await ReadCoverageAsync(observer, fixture, seed));
        if (purchased)
        {
            var fresh = CancellationFor(fixture, Assert.IsType<PurchaseOrderDetail>(winner.Detail).Header);
            Assert.Equal(200, (await PurchaseHandler(observer).CancelAsync(fresh, Token)).Status);
            Assert.Equal((0m, 0m, 0m, 9m), await ReadCoverageAsync(observer, fixture, seed));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseCancelSql_ReservationUsesCoverageCommittedAtItsTurn(bool cancellationFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var target = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0] with { Quantity = 6.001m, Allocations = [new(seed.Demand1, 6.001m)] }]
        });
        var original = await ConfirmForCancellationAsync(fixture, target);
        var cancel = CancellationFor(fixture, original.Header);
        var reserve = ReservationCommand(fixture, seed, cancellationFirst ? 3m : 2.999m);
        await using var observer = fixture.Db();
        var rejected = await ReservationStore(observer).CreateAsync(ReservationCommand(fixture, seed, 3m), Token);
        Assert.Equal((409, "ALLOCATION_EXCEEDED"), (rejected.Status, rejected.Code));
        if (cancellationFirst)
        {
            var (cancelled, held) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).CancelAsync(cancel, Token),
                db => ReservationStore(db).CreateAsync(reserve, Token));
            Assert.Equal((200, 201), (cancelled.Status, held.Status));
        }
        else
        {
            var (held, cancelled) = await RacePurchaseAsync(fixture, db => ReservationStore(db).CreateAsync(reserve, Token),
                db => PurchaseHandler(db).CancelAsync(cancel, Token));
            Assert.Equal((201, 200), (held.Status, cancelled.Status));
        }
        Assert.Equal((0m, reserve.Quantity, 0m, 9m - reserve.Quantity), await ReadCoverageAsync(observer, fixture, seed));
        var stock = await observer.Set<StockBalance>().AsNoTracking().SingleAsync(row => row.ProductId == seed.Product1, Token);
        Assert.Equal((25m, reserve.Quantity), (stock.OnHand, stock.Reserved));
        Assert.False(await observer.Set<StockMovement>().AnyAsync(row => row.ProductId == seed.Product1, Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseCancelSql_SerializesOtherConfirmationAcrossMultipleDemandRoots(bool cancellationFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var target = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0] with { Quantity = 2.5m, Allocations = [new(seed.Demand1, 1.5m), new(seed.AlternateDemand, 1m)] }]
        });
        var shared = cancellationFirst ? 7.501m : 7.5m;
        var next = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0] with { Quantity = shared + 2m, Allocations = [new(seed.AlternateDemand, 2m), new(seed.Demand1, shared)] }]
        });
        var original = await ConfirmForCancellationAsync(fixture, target);
        var cancellation = CancellationFor(fixture, original.Header);
        Task<PurchaseOrderResult> Cancel(OfficeSupplyDbContext db) => PurchaseHandler(db).CancelAsync(cancellation, Token);
        Task<PurchaseOrderResult> Confirm(OfficeSupplyDbContext db) => PurchaseHandler(db).ConfirmAsync(next, Token);
        if (cancellationFirst)
        {
            await using var blocked = fixture.Db();
            var before = await Confirm(blocked);
            Assert.Equal((409, "ALLOCATION_EXCEEDED"), (before.Status, before.Code));
        }
        var (first, second) = cancellationFirst
            ? await RacePurchaseAsync(fixture, Cancel, Confirm)
            : await RacePurchaseAsync(fixture, Confirm, Cancel);
        Assert.Equal((200, 200), (first.Status, second.Status));
        await using var observer = fixture.Db();
        Assert.Equal((0m, 0m, shared, 9m - shared), await ReadCoverageAsync(observer, fixture, seed));
        var allocations = await observer.Set<PurchaseOrder>().AsNoTracking().Include(row => row.Items).ThenInclude(row => row.Allocations)
            .SingleAsync(row => row.Id == target.Id, Token);
        Assert.All(allocations.Items.SelectMany(row => row.Allocations), row => Assert.Equal(row.Quantity, row.CancelledQuantity));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task PurchaseCancelSql_RequisitionGuardPreservesOnlyHistoricalPurchases(bool poFirst, bool confirmed)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var target = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var cancellation = confirmed
            ? CancellationFor(fixture, (await ConfirmForCancellationAsync(fixture, target)).Header)
            : CancellationFor(target);
        Task<PurchaseOrderResult> CancelOrder(OfficeSupplyDbContext db) => PurchaseHandler(db).CancelAsync(cancellation, Token);
        Task<bool> CancelRequisition(OfficeSupplyDbContext db) => confirmed
            ? ReadCancellationGuardAsync(db, seed.Requisition)
            : CancelFixtureAsync(db, seed.Requisition, fixture.Buyer.Id);
        PurchaseOrderResult order;
        bool allowed;
        if (poFirst)
            (order, allowed) = await RacePurchaseAsync(fixture, CancelOrder, CancelRequisition);
        else
            (allowed, order) = await RacePurchaseAsync(fixture, CancelRequisition, CancelOrder);
        Assert.Equal(200, order.Status);
        Assert.Equal(!confirmed, allowed);
        await using var observer = fixture.Db();
        var saved = await observer.Set<Requisition>().AsNoTracking().SingleAsync(row => row.Id == seed.Requisition, Token);
        Assert.Equal(confirmed ? RequisitionStatus.Approved : RequisitionStatus.Cancelled, saved.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseCancelSql_ReplayAndDifferentKeysApplyOnlyOneRelease(bool replay)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var target = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var original = await ConfirmForCancellationAsync(fixture, target);
        var one = CancellationFor(fixture, original.Header);
        var two = replay ? one : one with { Key = Guid.NewGuid() };
        var (winner, rival) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).CancelAsync(one, Token),
            db => PurchaseHandler(db).CancelAsync(two, Token));
        Assert.Equal(200, winner.Status);
        Assert.Equal(replay ? (200, null) : (412, "CONCURRENCY_CONFLICT"), (rival.Status, rival.Code));
        if (replay) Assert.Equal(winner.Detail?.Header.Version, rival.Detail?.Header.Version);

        await using var observer = fixture.Db();
        Assert.Equal(1, await observer.AuditLogs.CountAsync(row => row.ResourceId == one.Id && row.Action == "purchase-order.cancel", Token));
        Assert.Equal(1, await observer.Set<IdempotencyRecord>().CountAsync(row =>
            row.UserId == fixture.Buyer.Id && row.Operation == "purchase-order.cancel", Token));
        Assert.Equal((0m, 0m, 0m, 9m), await ReadCoverageAsync(observer, fixture, seed));
    }

    [Fact]
    public async Task PurchaseCancelSql_ExpiredKeyCannotCancelTheSameOrderAgain()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var target = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var original = await ConfirmForCancellationAsync(fixture, target);
        var command = CancellationFor(fixture, original.Header);
        await using var writer = fixture.Db();
        var first = await PurchaseHandler(writer).CancelAsync(command, Token);
        Assert.Equal(200, first.Status);
        var cancelled = Assert.IsType<PurchaseOrderDetail>(first.Detail);

        await using var later = fixture.Db();
        var handler = PurchaseHandler(later, new LifecycleClock(Now.AddDays(8)));
        var repeated = await handler.CancelAsync(
            command with { Version = Convert.FromBase64String(cancelled.Header.Version) }, Token);
        Assert.Equal((409, "INVALID_STATE"), (repeated.Status, repeated.Code));

        await using var observer = fixture.Db();
        Assert.Equal(1, await observer.AuditLogs.CountAsync(row =>
            row.ResourceId == command.Id && row.Action == "purchase-order.cancel", Token));
        Assert.Equal((0m, 0m, 0m, 9m), await ReadCoverageAsync(observer, fixture, seed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PurchaseCancelSql_ShortageReadsOnlyCommittedCoverage(bool releaseFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var target = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var original = await ConfirmForCancellationAsync(fixture, target);
        var cancellation = CancellationFor(fixture, original.Header);
        PurchaseOrderResult order;
        (decimal Fulfilled, decimal Held, decimal Open, decimal Shortage) read;
        if (releaseFirst)
            (order, read) = await RacePurchaseAsync(fixture, db => PurchaseHandler(db).CancelAsync(cancellation, Token),
                db => ReadCoverageAsync(db, fixture, seed));
        else
            (read, order) = await RacePurchaseAsync(fixture, db => ReadCoverageAsync(db, fixture, seed),
                db => PurchaseHandler(db).CancelAsync(cancellation, Token));
        Assert.Equal(200, order.Status);
        Assert.Equal(releaseFirst ? (0m, 0m, 0m, 9m) : (0m, 0m, 1.5m, 7.5m), read);
    }

    private static async Task<bool> ReadCancellationGuardAsync(OfficeSupplyDbContext db, Guid requisitionId)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, Token);
        await RequisitionWriteLocks.ById(db, requisitionId).SingleAsync(Token);
        var allowed = await RequisitionCancellationBoundary.CanCancelAsync(db, requisitionId, Token);
        await tx.CommitAsync(Token);
        return allowed;
    }
}
