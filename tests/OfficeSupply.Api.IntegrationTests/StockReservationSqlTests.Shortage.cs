using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    [Fact]
    public async Task Shortage_AggregatesAmountsPerLineAndWarehouseAndFiltersBeforePaging()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var first = await SeedReleaseAsync(fixture, 3.125m);
        Assert.Equal(201, (await Reserve(db).CreateAsync(fixture.Command(fixture.First, 2m), Token)).Status);
        Assert.Equal(201, (await Reserve(db).CreateAsync(fixture.Command(fixture.Competing, 1.250m), Token)).Status);
        Assert.Equal(201, (await Reserve(db).CreateAsync(fixture.Command(fixture.Independent, 10m), Token)).Status);
        await db.Database.ExecuteSqlAsync($"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE [inventory].[StockReservations] SET ConsumedQuantity=0.125, ReleasedQuantity=0.250 WHERE Id={first.Id};
            UPDATE [inventory].[StockBalances] SET Reserved=Reserved-0.375
                WHERE WarehouseId={fixture.Warehouse} AND ProductId={fixture.First.ProductId};
            INSERT INTO [inventory].[StockReservations](Id,RequisitionItemId,WarehouseId,Quantity,ConsumedQuantity,ReleasedQuantity,CreatedAt)
            VALUES ({Guid.NewGuid()}, {fixture.First.Id}, {fixture.InactiveCentral}, 0.125, 0, 0, {Now});
            COMMIT;
            """, Token);
        var query = Query(fixture);
        var all = await Shortages(db).ListAsync(fixture.Buyer.Id, query, Token);
        var rows = Assert.IsType<AdministrationPage<ShortageLine>>(all.Page);
        Assert.Equal(4, rows.TotalCount);
        Assert.Equal((4.875m, 5.125m), Quantities(rows.Items.Single(row => row.RequisitionItemId == fixture.First.Id)));
        Assert.Equal((1.250m, 8.750m), Quantities(rows.Items.Single(row => row.RequisitionItemId == fixture.Competing.Id)));
        Assert.Equal((0m, 10m), Quantities(rows.Items.Single(row => row.RequisitionItemId == fixture.MissingStock.Id)));
        Assert.Equal((10m, 0m), Quantities(rows.Items.Single(row => row.RequisitionItemId == fixture.Independent.Id)));
        Assert.All(rows.Items, row => Assert.Equal((0m, 0m), (row.Coverage.Fulfilled, row.Coverage.OpenPurchase)));

        var seen = new List<Guid>();
        for (var page = 1; page <= 3; page++)
        {
            var filtered = await Shortages(db).ListAsync(fixture.Buyer.Id, query with { ShortageStatus = "shortage", Page = page, PageSize = 1 }, Token);
            Assert.NotNull(filtered.Page);
            Assert.Equal(3, filtered.Page.TotalCount);
            seen.Add(Assert.Single(filtered.Page.Items).RequisitionItemId);
        }
        Assert.Equal(rows.Items.Where(row => row.Shortage > 0m).Select(row => row.RequisitionItemId), seen);
        var covered = await Shortages(db).ListAsync(fixture.Buyer.Id, query with { ShortageStatus = "covered", PageSize = 1 }, Token);
        Assert.NotNull(covered.Page);
        Assert.Equal(fixture.Independent.Id, Assert.Single(covered.Page.Items).RequisitionItemId);
        var backwards = await Shortages(db).ListAsync(fixture.Buyer.Id, query with { Sort = "-requisitionNumber", PageSize = 1 }, Token);
        Assert.NotNull(backwards.Page);
        Assert.Equal(fixture.Independent.Id, Assert.Single(backwards.Page.Items).RequisitionItemId);

        var current = await db.Set<StockReservation>().SingleAsync(row => row.Id == first.Id, Token);
        var release = await Reserve(db).ReleaseAsync(ReleaseCommand(fixture, first with { Version = RowVersions.Encode(db, current) }), Token);
        Assert.Equal(200, release.Status);
        var after = await Shortages(db).ListAsync(fixture.Buyer.Id, query with
        {
            DepartmentId = fixture.Requisitions[0].DepartmentId,
            ProductId = fixture.First.ProductId,
            RequisitionId = fixture.First.RequisitionId
        }, Token);
        Assert.NotNull(after.Page);
        Assert.Equal((2.125m, 7.875m), Quantities(Assert.Single(after.Page.Items)));

        static (decimal, decimal) Quantities(ShortageLine line) => (line.Coverage.Reserved, line.Shortage);
    }

    [Fact]
    public async Task Shortage_DetectsOverCoverageBeforeFilteringAndDoesNotSwallowUnrelatedRows()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        db.Add(new StockReservation(fixture.First.Id, fixture.Warehouse, 10.001m, Now, fixture.Buyer.Id));
        await db.SaveChangesAsync(Token);
        foreach (var status in new[] { "shortage", "covered", "all" })
        {
            var result = await Shortages(db).ListAsync(fixture.Buyer.Id, Query(fixture) with { ShortageStatus = status, Page = 2, PageSize = 1 }, Token);
            Assert.Equal((409, "DEMAND_COVERAGE_INCONSISTENT"), (result.Status, result.Code));
        }
        var other = await Shortages(db).ListAsync(fixture.Buyer.Id, Query(fixture) with { ProductId = fixture.Independent.ProductId }, Token);
        Assert.NotNull(other.Page);
        Assert.Equal(fixture.Independent.Id, Assert.Single(other.Page.Items).RequisitionItemId);
        Assert.Equal("DEMAND_COVERAGE_INCONSISTENT", (await Reserve(db)
            .CreateAsync(fixture.Command(fixture.First, 1m), Token)).Code);
    }

    [Fact]
    public async Task Shortage_RejectsInvalidCountersEvenWhenTheNetHeldLooksValid()
    {
        await using var fixture = await Fixture.CreateAsync();
        var created = await SeedReleaseAsync(fixture);
        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            ALTER TABLE [inventory].[StockReservations] NOCHECK CONSTRAINT [CK_StockReservations_Quantities];
            UPDATE [inventory].[StockReservations] SET ConsumedQuantity=-0.125, ReleasedQuantity=0.125 WHERE Id={created.Id};
            COMMIT;
            """, Token);
        try
        {
            var result = await Shortages(db).ListAsync(fixture.Buyer.Id, Query(fixture), Token);
            Assert.Equal((409, "DEMAND_COVERAGE_INCONSISTENT"), (result.Status, result.Code));
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                UPDATE [inventory].[StockReservations] SET ConsumedQuantity=0, ReleasedQuantity=0 WHERE Id={created.Id};
                ALTER TABLE [inventory].[StockReservations] WITH CHECK CHECK CONSTRAINT [CK_StockReservations_Quantities];
                COMMIT;
                """, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Shortage_MaximumDecimalQuantity_PreservesTheLastFractionalUnit()
    {
        const decimal maximum = 999999999999999.999m;
        await using var fixture = await Fixture.CreateAsync(onHand: maximum, demand: maximum);
        await SeedReleaseAsync(fixture, maximum - 0.001m);
        await using var db = fixture.Db();
        var result = await Shortages(db).ListAsync(fixture.Buyer.Id, Query(fixture) with
        {
            RequisitionId = fixture.First.RequisitionId,
            ProductId = fixture.First.ProductId,
            ShortageStatus = "shortage"
        }, Token);
        Assert.NotNull(result.Page);
        var row = Assert.Single(result.Page.Items);
        Assert.Equal((maximum, maximum - 0.001m, 0.001m), (row.Requested, row.Coverage.Reserved, row.Shortage));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Shortage_ConcurrentUncommittedReserveOrRelease_ReadsOnlyCommittedCoverage(bool releasing)
    {
        await using var fixture = await Fixture.CreateAsync();
        var created = releasing ? await SeedReleaseAsync(fixture, 3.125m) : null;
        var gate = new CommitGate();
        await using var writer = fixture.Db(gate);
        await using var reader = fixture.Db();
        await using var observer = fixture.Db();
        var mutation = created is null
            ? Reserve(writer).CreateAsync(fixture.Command(fixture.First, 3.125m), Token)
            : Reserve(writer).ReleaseAsync(ReleaseCommand(fixture, created), Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var read = Shortages(reader).ListAsync(fixture.Buyer.Id, Query(fixture) with { RequisitionId = fixture.First.RequisitionId }, Token);
        await VerifyWaitAsync(observer, gate, session, mutation, read);
        Assert.Equal(releasing ? 200 : 201, (await mutation).Status);
        var result = await read;
        Assert.NotNull(result.Page);
        var line = Assert.Single(result.Page.Items, row => row.RequisitionItemId == fixture.First.Id);
        Assert.Equal(releasing ? (0m, 10m) : (3.125m, 6.875m), (line.Coverage.Reserved, line.Shortage));
    }

    [Fact]
    public async Task Shortage_CountAndPageShareOneViewWhenAnotherSessionChangesTheMatch()
    {
        await using var fixture = await Fixture.CreateAsync();
        var gate = new ShortageCountGate();
        await using var reader = fixture.Db(gate);
        await using var writer = fixture.Db();
        await using var observer = fixture.Db();
        var query = Query(fixture) with { ProductId = fixture.First.ProductId, RequisitionId = fixture.First.RequisitionId, ShortageStatus = "shortage" };
        var read = Shortages(reader).ListAsync(fixture.Buyer.Id, query, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var reserve = Reserve(writer).CreateAsync(fixture.Command(fixture.First, 10m), Token);
        try { await AssertBlockedAsync(observer, session, reserve); }
        finally
        {
            gate.Resume.TrySetResult();
            await Task.WhenAll(read, reserve);
        }

        var original = await read;
        Assert.NotNull(original.Page);
        Assert.Equal(1, original.Page.TotalCount);
        Assert.Equal(10m, Assert.Single(original.Page.Items).Shortage);
        Assert.Equal(201, (await reserve).Status);
        var after = await Shortages(observer).ListAsync(fixture.Buyer.Id, query, Token);
        Assert.NotNull(after.Page);
        Assert.Equal(0, after.Page.TotalCount);
    }

    private static ShortageQueries Shortages(OfficeSupplyDbContext db) => new(db, new PermissionReader(db));

    private static ShortageQuery Query(Fixture fixture) =>
        new(fixture.Requisitions[0].CycleId, null, null, null, "all", "requisitionNumber", 1, 25);

    private sealed class ShortageCountGate : DbCommandInterceptor
    {
        internal TaskCompletionSource<int> Session { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("SELECT COUNT(*)", StringComparison.Ordinal) &&
                command.CommandText.Contains("[RequisitionItems]", StringComparison.Ordinal) &&
                Session.TrySetResult(Assert.IsType<SqlConnection>(command.Connection).ServerProcessId))
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            return result;
        }
    }
}
