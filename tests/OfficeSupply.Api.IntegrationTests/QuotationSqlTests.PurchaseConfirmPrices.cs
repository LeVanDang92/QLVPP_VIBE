using System.Data;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Procurement;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PurchaseConfirmSql_ConcurrentEffectivePriceWriteCannotCommitAStaleSnapshot(bool confirmFirst)
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true, purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture, scheduleFuturePrice: false);
        var input = PurchaseInput(seed, fixture);
        var firstPurchase = await StageConfirmationAsync(fixture, input);
        await using (var db = fixture.Db())
            Assert.Equal(200, (await PurchaseHandler(db).ConfirmAsync(firstPurchase, Token)).Status);

        var nextPurchase = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0] with { QuotationItemId = null, PriceId = seed.CurrentPrice }]
        });
        var change = PriceCommand(fixture) with { UnitPrice = 11m };
        SupplierPriceResult priced;
        PurchaseOrderResult confirmed;
        if (confirmFirst)
            (confirmed, priced) = await RacePurchaseAsync(fixture,
                db => PurchaseHandler(db).ConfirmAsync(nextPurchase, Token), db => PriceStore(db).CreateAsync(change, Token));
        else
            (priced, confirmed) = await RacePurchaseAsync(fixture,
                db => PriceStore(db).CreateAsync(change, Token), db => PurchaseHandler(db).ConfirmAsync(nextPurchase, Token));

        Assert.Equal(201, priced.Status);
        Assert.Equal(confirmFirst ? (200, null) : (409, "PO_PRICE_PREVIEW_CHANGED"), (confirmed.Status, confirmed.Code));
        await using var observer = fixture.Db();
        var stored = await observer.Set<PurchaseOrder>().Include(row => row.Items).AsNoTracking()
            .SingleAsync(row => row.Id == nextPurchase.Id, Token);
        Assert.Equal(confirmFirst ? PurchaseOrderStatus.Confirmed : PurchaseOrderStatus.Draft, stored.Status);
        var line = Assert.Single(stored.Items);
        Assert.Equal((5m, seed.CurrentPrice), (line.UnitPrice, line.PriceId));
        Assert.Equal(confirmFirst ? (0m, 0m, 3m, 6m) : (0m, 0m, 1.5m, 7.5m), await ReadCoverageAsync(observer, fixture, seed));
    }

    [Fact]
    public async Task PurchaseConfirmSql_FirstPurchasesWithIndependentDemandAndQuotesShareThePriceKey()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var one = await StageConfirmationAsync(fixture, input);
        var quote = new Quotation($"QTN-{Guid.NewGuid():N}"[..25], new(fixture.Supplier, ValidThrough, "VND", null,
            [new(fixture.Product, fixture.Unit, 1m, 12m)]), Now, fixture.Buyer.Id);
        Assert.Null(quote.Apply(QuotationAction.Submit, ValidThrough, Now, fixture.Buyer.Id));
        Assert.Null(quote.Apply(QuotationAction.Accept, ValidThrough, Now, fixture.Buyer.Id));
        await using (var db = fixture.Db())
        {
            db.Add(quote);
            await db.SaveChangesAsync(Token);
        }
        var two = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0] with { QuotationItemId = Assert.Single(quote.Items).Id, Allocations = [new(seed.AlternateDemand, 1.5m)] }]
        });
        var (winner, rival) = await RacePurchaseAsync(fixture,
            db => PurchaseHandler(db).ConfirmAsync(one, Token), db => PurchaseHandler(db).ConfirmAsync(two, Token));
        Assert.Equal(200, winner.Status);
        Assert.Equal(200, rival.Status);
        Assert.Equal(5m, Assert.Single(winner.Detail!.Items).UnitPrice);
        Assert.Equal(12m, Assert.Single(rival.Detail!.Items).UnitPrice);
    }

    [Fact]
    public async Task PurchaseConfirmSql_RechecksMissingEvidenceExpiredQuoteAndIneligibleMasterData()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var command = await StageConfirmationAsync(fixture, input);
        await using (var afterMidnight = fixture.Db())
        {
            var expired = await PurchaseHandler(afterMidnight, new LifecycleClock(Now.AddDays(1))).ConfirmAsync(command, Token);
            Assert.Equal((409, "PO_SOURCE_INELIGIBLE"), (expired.Status, expired.Code));
        }
        await using (var db = fixture.Db())
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE procurement.PurchaseOrderItems SET QuotationItemId=NULL, PriceId={seed.CurrentPrice} WHERE PurchaseOrderId={command.Id}
                """, Token);
            var unsupported = await PurchaseHandler(db).ConfirmAsync(command, Token);
            Assert.Equal((409, "QUOTATION_REQUIRED"), (unsupported.Status, unsupported.Code));
        }
        await using (var db = fixture.Db())
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE [supplier].[Suppliers] SET IsActive=0 WHERE Id={fixture.Supplier}
                """, Token);
            var inactive = await PurchaseHandler(db).ConfirmAsync(command, Token);
            Assert.Equal((409, "PO_MASTER_DATA_INELIGIBLE"), (inactive.Status, inactive.Code));
            Assert.Equal((0m, 0m, 0m, 9m), await ReadCoverageAsync(db, fixture, seed));
        }
    }

    [Fact]
    public async Task PurchaseConfirmSql_DeadlockRetryRereadsDraftAndRecordsOneCommit()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var command = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var gate = new PriceDeadlockGate(fixture.OtherSupplier);
        await using var victim = fixture.Db(gate);
        await using var blocker = fixture.Db();
        await using var observer = fixture.Db();
        await using var tx = await blocker.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, Token);
        await blocker.Database.ExecuteSqlAsync($"""
            SELECT Id FROM [supplier].[Suppliers] WITH (XLOCK,HOLDLOCK,ROWLOCK) WHERE Id={fixture.OtherSupplier};
            """, Token);
        var attempt = PurchaseHandler(victim).ConfirmAsync(command, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = SupplierPriceStore.LockPriceKey(blocker, new(fixture.Supplier, fixture.Product, "VND")).CountAsync(Token);
        try { await ObserveWriteLockAsync(observer, session, rival); }
        finally { gate.Resume.TrySetResult(); }
        Assert.Equal(2, await rival.WaitAsync(TimeSpan.FromSeconds(15), Token));
        await tx.CommitAsync(Token);
        Assert.Equal(200, (await attempt.WaitAsync(TimeSpan.FromSeconds(15), Token)).Status);
        Assert.Equal(1205, gate.SqlError);
        Assert.Equal(1, await observer.AuditLogs.CountAsync(row => row.ResourceId == command.Id && row.Action == "purchase-order.confirm", Token));
        Assert.Equal(1, await observer.Set<IdempotencyRecord>().CountAsync(row => row.UserId == fixture.Buyer.Id &&
            row.Operation == "purchase-order.confirm", Token));
        Assert.Equal((0m, 0m, 1.5m, 7.5m), await ReadCoverageAsync(observer, fixture, seed));
    }
}
