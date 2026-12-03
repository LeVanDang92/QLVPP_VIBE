using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    private const string ReleaseAction = "consolidations.reservations.release";

    [Fact]
    public async Task Release_ExistingConsumptionAndInactiveCatalog_PreservesOriginalQuantitiesAndHistory()
    {
        await using var fixture = await Fixture.CreateAsync();
        var created = await SeedReleaseAsync(fixture);
        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE [inventory].[StockReservations] SET [ConsumedQuantity]=1.125,[ReleasedQuantity]=0.250 WHERE Id={created.Id};
            UPDATE [inventory].[StockBalances] SET [Reserved]=1.750 WHERE WarehouseId={fixture.Warehouse} AND ProductId={fixture.First.ProductId};
            UPDATE [inventory].[Warehouses] SET [IsActive]=0 WHERE Id={fixture.Warehouse};
            UPDATE [catalog].[Products] SET [IsActive]=0,[UnitOfMeasureId]={fixture.OtherUnit} WHERE Id={fixture.First.ProductId};
            UPDATE [catalog].[UnitsOfMeasure] SET [IsActive]=0 WHERE Id IN ({fixture.Unit},{fixture.OtherUnit});
            UPDATE [organization].[Departments] SET [IsActive]=0 WHERE Id={fixture.Requisitions[0].DepartmentId};
            COMMIT;
            """, Token);
        try
        {
            var tracked = await db.Set<StockReservation>().SingleAsync(row => row.Id == created.Id, Token);
            var originalVersion = RowVersions.Encode(db, tracked);
            var balance = await db.Set<StockBalance>().SingleAsync(row => row.WarehouseId == fixture.Warehouse &&
                row.ProductId == fixture.First.ProductId, Token);
            var balanceVersion = RowVersions.Encode(db, balance);
            var command = ReleaseCommand(fixture, created with { Version = originalVersion });
            var result = await Reserve(db).ReleaseAsync(command, Token);
            Assert.Equal(200, result.Status);
            Assert.NotNull(result.Data);
            Assert.Equal((3.125m, 1.125m, 2m, 0m), (result.Data.Quantity, result.Data.ConsumedQuantity,
                result.Data.ReleasedQuantity, result.Data.ActiveHeld));
            Assert.NotEqual(originalVersion, result.Data.Version);
            Assert.Equal(result, await Reserve(db).ReleaseAsync(command, Token));
            Assert.Equal(412, (await Reserve(db).ReleaseAsync(command with { Key = Guid.NewGuid() }, Token)).Status);
            Assert.Equal("RESERVATION_EXHAUSTED", (await Reserve(db).ReleaseAsync(
                ReleaseCommand(fixture, result.Data), Token)).Code);
            await fixture.CheckAsync(fixture.First, 10m, 0m, 1);
            var updatedBalance = await db.Set<StockBalance>().SingleAsync(row => row.WarehouseId == fixture.Warehouse &&
                row.ProductId == fixture.First.ProductId, Token);
            Assert.NotEqual(balanceVersion, RowVersions.Encode(db, updatedBalance));
            var audit = await db.AuditLogs.SingleAsync(row => row.ActorId == command.Actor && row.Action == ReleaseAction, Token);
            Assert.Equal((created.Id, command.Reason), (audit.ResourceId, audit.Reason));
            using var auditPayload = JsonDocument.Parse(Assert.IsType<string>(audit.AfterJson));
            Assert.Equal(1.750m, auditPayload.RootElement.GetProperty("Released").GetDecimal());
            Assert.Equal(1, await db.Set<IdempotencyRecord>().CountAsync(row => row.UserId == command.Actor && row.Operation == ReleaseAction, Token));
            Assert.Equal(0, await db.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value] FROM [notification].[OutboxMessages] WHERE CreatedBy={command.Actor}
                """).SingleAsync(Token));
        }
        finally
        {
            // The seeded central warehouse is shared only by these sequential tests.
            await db.Database.ExecuteSqlAsync($"UPDATE [inventory].[Warehouses] SET [IsActive]=1 WHERE Id={fixture.Warehouse}",
                CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Release_ConcurrentRequests_RespectVersionAndReplay(bool sameKey)
    {
        await using var fixture = await Fixture.CreateAsync();
        var command = ReleaseCommand(fixture, await SeedReleaseAsync(fixture));
        var gate = new CommitGate();
        await using var first = fixture.Db(gate);
        await using var second = fixture.Db();
        await using var observer = fixture.Db();
        var winner = Reserve(first).ReleaseAsync(command, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = Reserve(second).ReleaseAsync(sameKey ? command : command with { Key = Guid.NewGuid() }, Token);
        await VerifyWaitAsync(observer, gate, session, winner, rival);
        Assert.Equal(200, (await winner).Status);
        if (sameKey) Assert.Equal(await winner, await rival);
        else Assert.Equal(412, (await rival).Status);
        Assert.Equal(1, await observer.AuditLogs.CountAsync(row => row.ActorId == command.Actor && row.Action == ReleaseAction, Token));
        await fixture.CheckAsync(fixture.First, 10m, 0m, 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Release_ConcurrentReserve_ChangesCoverageWithinSharedDemandAndStockLocks(bool releaseFirst)
    {
        await using var fixture = await Fixture.CreateAsync();
        var release = ReleaseCommand(fixture, await SeedReleaseAsync(fixture, 7m));
        var reserve = fixture.Command(fixture.First, releaseFirst ? 4m : 2m);
        var gate = new CommitGate();
        await using var first = fixture.Db(gate);
        await using var second = fixture.Db();
        await using var observer = fixture.Db();
        var winner = releaseFirst ? Reserve(first).ReleaseAsync(release, Token) : Reserve(first).CreateAsync(reserve, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = releaseFirst ? Reserve(second).CreateAsync(reserve, Token) : Reserve(second).ReleaseAsync(release, Token);
        await VerifyWaitAsync(observer, gate, session, winner, rival);
        Assert.Equal(releaseFirst ? 200 : 201, (await winner).Status);
        Assert.Equal(releaseFirst ? 201 : 200, (await rival).Status);
        await fixture.CheckAsync(fixture.First, 10m, reserve.Quantity, 2);
    }

    [Fact]
    public async Task Release_ConcurrentCancellation_PreservesHistoricalDependency()
    {
        await using var fixture = await Fixture.CreateAsync();
        var command = ReleaseCommand(fixture, await SeedReleaseAsync(fixture));
        var cancel = await fixture.CancelAsync();
        var gate = new CommitGate();
        await using var first = fixture.Db(gate);
        await using var second = fixture.Db();
        await using var observer = fixture.Db();
        var release = Reserve(first).ReleaseAsync(command, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var cancellation = Requests(second).ChangeSubmissionAsync(cancel, Token);
        await VerifyWaitAsync(observer, gate, session, release, cancellation);
        Assert.Equal(200, (await release).Status);
        Assert.Equal((409, "REQUISITION_DOWNSTREAM_BLOCKED"), ((await cancellation).Status, (await cancellation).Code));
        Assert.Equal(RequisitionStatus.Approved, await observer.Set<Requisition>().Where(row => row.Id == cancel.Id)
            .Select(row => row.Status).SingleAsync(Token));
        await fixture.CheckAsync(fixture.First, 10m, 0m, 1);
    }

    [Theory]
    [InlineData("reservation-or-audit")]
    [InlineData("idempotency")]
    public async Task Release_FailureAfterFlush_RollsBackAllEffects(string phase)
    {
        await using var fixture = await Fixture.CreateAsync();
        var command = ReleaseCommand(fixture, await SeedReleaseAsync(fixture));
        await using (var failing = fixture.Db(new SaveFailure(phase)))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Reserve(failing).ReleaseAsync(command, Token));
        await fixture.CheckAsync(fixture.First, 10m, 3.125m, 1);
        await using var db = fixture.Db();
        Assert.False(await db.AuditLogs.AnyAsync(row => row.ActorId == command.Actor && row.Action == ReleaseAction, Token));
        Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == command.Actor && row.Operation == ReleaseAction, Token));
        Assert.Equal(200, (await Reserve(db).ReleaseAsync(command, Token)).Status);
        await fixture.CheckAsync(fixture.First, 10m, 0m, 1);
    }

    [Fact]
    public async Task Release_InconsistentBalance_ReturnsConflictWithoutRepairingIt()
    {
        await using var fixture = await Fixture.CreateAsync();
        var created = await SeedReleaseAsync(fixture);
        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"""
            UPDATE [inventory].[StockBalances] SET Reserved=4
            WHERE WarehouseId={fixture.Warehouse} AND ProductId={fixture.First.ProductId};
            """, Token);
        var command = ReleaseCommand(fixture, created);
        var result = await Reserve(db).ReleaseAsync(command, Token);
        Assert.Equal((409, "STOCK_RESERVATION_INCONSISTENT"), (result.Status, result.Code));
        var held = await db.Set<StockReservation>().AsNoTracking().SingleAsync(row => row.Id == created.Id, Token);
        Assert.Equal(3.125m, held.ActiveHeld);
        Assert.Equal(4m, await db.Set<StockBalance>().Where(row => row.WarehouseId == fixture.Warehouse &&
            row.ProductId == fixture.First.ProductId).Select(row => row.Reserved).SingleAsync(Token));
        Assert.False(await db.AuditLogs.AnyAsync(row => row.ActorId == command.Actor && row.Action == ReleaseAction, Token));
    }

    [Fact]
    public async Task Release_AuditSqlFailure_RollsBackCountersAndVersion()
    {
        await using var fixture = await Fixture.CreateAsync();
        var created = await SeedReleaseAsync(fixture);
        var command = ReleaseCommand(fixture, created);
        await using (var failing = fixture.Db(new AuditSqlFailure()))
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => Reserve(failing).ReleaseAsync(command, Token));
            Assert.Equal(51002, Assert.IsType<SqlException>(error.GetBaseException()).Number);
        }
        await using var db = fixture.Db();
        var reservation = await db.Set<StockReservation>().SingleAsync(row => row.Id == created.Id, Token);
        Assert.Equal(created.Version, RowVersions.Encode(db, reservation));
        Assert.Equal(0m, reservation.ReleasedQuantity);
        await fixture.CheckAsync(fixture.First, 10m, 3.125m, 1);
    }

    [Fact]
    public async Task Release_SqlDeadlockRetry_DoesNotReplaceTheClientsVersion()
    {
        await using var fixture = await Fixture.CreateAsync();
        var command = ReleaseCommand(fixture, await SeedReleaseAsync(fixture));
        var gate = new DeadlockCommit(fixture.Warehouse, fixture.Independent.ProductId);
        await using var victim = fixture.Db(gate);
        await using var holder = fixture.Db();
        await using var observer = fixture.Db();
        await using var transaction = await holder.Database.BeginTransactionAsync(Token);
        await holder.Database.ExecuteSqlAsync($"""
            DECLARE @balance decimal(18,3);
            SELECT @balance=Reserved FROM [inventory].[StockBalances] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_StockBalances))
            WHERE WarehouseId={fixture.Warehouse} AND ProductId={fixture.Independent.ProductId};
            """, Token);
        var release = Reserve(victim).ReleaseAsync(command, Token);
        var session = await gate.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var blockingWrite = holder.Database.ExecuteSqlAsync($"""
            DECLARE @locked uniqueidentifier;
            SELECT @locked=Id FROM [procurement].[Requisitions] WITH (UPDLOCK, ROWLOCK, INDEX(PK_Requisitions))
            WHERE Id={fixture.First.RequisitionId};
            UPDATE [inventory].[StockReservations] SET UpdatedAt={Now} WHERE Id={command.ReservationId};
            """, Token);
        try { await AssertBlockedAsync(observer, session, blockingWrite); }
        finally { gate.Resume.TrySetResult(); }
        await blockingWrite.WaitAsync(TimeSpan.FromSeconds(15), Token);
        await transaction.CommitAsync(Token);
        Assert.Equal(412, (await release.WaitAsync(TimeSpan.FromSeconds(15), Token)).Status);
        Assert.Equal(1205, gate.ErrorNumber);
        Assert.False(await observer.AuditLogs.AnyAsync(row => row.ActorId == command.Actor && row.Action == ReleaseAction, Token));
        Assert.False(await observer.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == command.Actor && row.Operation == ReleaseAction, Token));
        await fixture.CheckAsync(fixture.First, 10m, 3.125m, 1);
    }

    private static async Task<StockReservationData> SeedReleaseAsync(Fixture fixture, decimal quantity = 3.125m)
    {
        await using var db = fixture.Db();
        var result = await Reserve(db).CreateAsync(fixture.Command(fixture.First, quantity), Token);
        Assert.Equal(201, result.Status);
        return Assert.IsType<StockReservationData>(result.Data);
    }

    private static ReleaseStockReservation ReleaseCommand(Fixture fixture, StockReservationData reservation) =>
        new(fixture.Buyer.Id, "release-test", Guid.NewGuid(), reservation.Id,
            Convert.FromBase64String(reservation.Version), "Release fixture");

    private static async Task VerifyWaitAsync(OfficeSupplyDbContext observer, CommitGate gate, int session, Task winner, Task rival)
    {
        try { await AssertBlockedAsync(observer, session, rival); }
        finally
        {
            gate.Resume.TrySetResult();
            await Task.WhenAll(winner, rival);
        }
    }
}
