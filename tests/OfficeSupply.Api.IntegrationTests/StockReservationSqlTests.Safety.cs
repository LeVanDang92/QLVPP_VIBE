using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    [Fact]
    public async Task Create_RechecksStateAndMasterData()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var command = fixture.Command(fixture.First, 1m);
        foreach (var status in new[] { "Draft", "PendingApproval", "Returned", "Rejected", "Cancelled", "PartiallyFulfilled", "Fulfilled" })
        {
            await db.Database.ExecuteSqlAsync($"UPDATE [procurement].[Requisitions] SET [Status]={status} WHERE [Id]={fixture.First.RequisitionId}", Token);
            Assert.Equal("INVALID_STATE", (await Reserve(db).CreateAsync(command, Token)).Code);
        }

        await db.Database.ExecuteSqlAsync($"""
            UPDATE [procurement].[Requisitions] SET [Status]=N'Approved' WHERE [Id]={fixture.First.RequisitionId};
            UPDATE [catalog].[Products] SET [UnitOfMeasureId]={fixture.OtherUnit} WHERE [Id]={fixture.First.ProductId};
            """, Token);
        Assert.Equal("RESERVATION_INELIGIBLE", (await Reserve(db).CreateAsync(command, Token)).Code);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE [catalog].[Products] SET [UnitOfMeasureId]={fixture.Unit}, [IsActive]=0 WHERE [Id]={fixture.First.ProductId};
            """, Token);
        Assert.Equal("RESERVATION_INELIGIBLE", (await Reserve(db).CreateAsync(command, Token)).Code);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE [catalog].[Products] SET [IsActive]=1 WHERE [Id]={fixture.First.ProductId};
            UPDATE [catalog].[UnitsOfMeasure] SET [IsActive]=0 WHERE [Id]={fixture.Unit};
            """, Token);
        Assert.Equal("RESERVATION_INELIGIBLE", (await Reserve(db).CreateAsync(command, Token)).Code);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE [catalog].[UnitsOfMeasure] SET [IsActive]=1 WHERE [Id]={fixture.Unit};
            UPDATE [organization].[Departments] SET [IsActive]=0 WHERE [Id]={fixture.Requisitions[0].DepartmentId};
            """, Token);
        Assert.Equal("RESERVATION_INELIGIBLE", (await Reserve(db).CreateAsync(command, Token)).Code);
        await fixture.CheckAsync(fixture.First, 10m, 0m, 0);
    }

    [Fact]
    public async Task DependencyBoundary_UnknownObjectInS45_DisablesBothGuardedOperations()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        await using (var transaction = await db.Database.BeginTransactionAsync(Token))
        {
            await db.Database.ExecuteSqlRawAsync("CREATE VIEW [inventory].[S45BoundaryProbe] AS SELECT 1 AS [Probe];", Token);
            Assert.False(await RequisitionCancellationBoundary.SupportsReservationsAsync(db, Token));
            Assert.False(await RequisitionCancellationBoundary.CanCancelAsync(db, fixture.First.RequisitionId, Token));
            await transaction.RollbackAsync(Token);
        }
        Assert.True(await RequisitionCancellationBoundary.SupportsReservationsAsync(db, Token));
    }

    [Fact]
    public async Task Create_AuditSqlFailure_RollsBackReservationAndReserved()
    {
        await using var fixture = await Fixture.CreateAsync();
        var command = fixture.Command(fixture.First, 4m);
        await using (var failing = fixture.Db(new AuditSqlFailure()))
        {
            var failure = await Assert.ThrowsAsync<DbUpdateException>(() => Reserve(failing).CreateAsync(command, Token));
            Assert.Equal(51002, Assert.IsType<SqlException>(failure.GetBaseException()).Number);
        }
        await fixture.CheckAsync(fixture.First, 10m, 0m, 0);
        await using var db = fixture.Db();
        Assert.False(await db.AuditLogs.AnyAsync(row => row.ActorId == command.Actor, Token));
        Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == command.Actor, Token));
    }

    [Theory]
    [InlineData("reservation-or-audit")]
    [InlineData("idempotency")]
    public async Task Create_FailureAfterDurableWrites_RollsBackWholeReservation(string phase)
    {
        await using var fixture = await Fixture.CreateAsync();
        var command = fixture.Command(fixture.First, 4m);
        await using (var failing = fixture.Db(new SaveFailure(phase)))
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Reserve(failing).CreateAsync(command, Token));
            Assert.Equal($"Fixture failure: {phase}", failure.Message);
        }

        await fixture.CheckAsync(fixture.First, 10m, 0m, 0);
        await using var db = fixture.Db();
        Assert.False(await db.AuditLogs.AnyAsync(row => row.ActorId == command.Actor, Token));
        Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == command.Actor, Token));
        Assert.Equal(201, (await Reserve(db).CreateAsync(command, Token)).Status);
        await fixture.CheckAsync(fixture.First, 10m, 4m, 1);
    }

    [Fact]
    public async Task Create_SqlDeadlockAfterFlush_RetriesAndRechecksStock()
    {
        await using var fixture = await Fixture.CreateAsync();
        var command = fixture.Command(fixture.First, 4m);
        var gate = new DeadlockCommit(fixture.Warehouse, fixture.Independent.ProductId);
        await using var victim = fixture.Db(gate);
        await using var holder = fixture.Db();
        await using var observer = fixture.Db();
        await using var transaction = await holder.Database.BeginTransactionAsync(Token);
        await holder.Database.ExecuteSqlAsync($"""
            DECLARE @balance decimal(18,3);
            SELECT @balance=[Reserved] FROM [inventory].[StockBalances] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_StockBalances))
            WHERE WarehouseId={fixture.Warehouse} AND ProductId={fixture.Independent.ProductId};
            """, Token);
        var attempt = Reserve(victim).CreateAsync(command, Token);
        var victimSession = await gate.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = holder.Database.ExecuteSqlAsync($"""
            DECLARE @locked uniqueidentifier;
            SELECT @locked=[Id] FROM [procurement].[Requisitions] WITH (UPDLOCK, ROWLOCK, INDEX(PK_Requisitions))
            WHERE [Id]={fixture.First.RequisitionId};
            UPDATE [catalog].[Products] SET [IsActive]=0 WHERE [Id]={fixture.First.ProductId};
            """, Token);
        try
        {
            await AssertBlockedAsync(observer, victimSession, rival);
        }
        finally
        {
            gate.Resume.TrySetResult();
        }
        await rival.WaitAsync(TimeSpan.FromSeconds(15), Token);
        await transaction.CommitAsync(Token);
        var result = await attempt.WaitAsync(TimeSpan.FromSeconds(15), Token);
        Assert.Equal("RESERVATION_INELIGIBLE", result.Code);
        Assert.Equal(1205, gate.ErrorNumber);
        await fixture.CheckAsync(fixture.First, 10m, 0m, 0);
        Assert.False(await observer.AuditLogs.AnyAsync(row => row.ActorId == command.Actor, Token));
        Assert.False(await observer.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == command.Actor, Token));
    }

    private sealed class SaveFailure(string phase) : SaveChangesInterceptor
    {
        private int _calls;

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (++_calls == (phase == "idempotency" ? 2 : 1))
                throw new InvalidOperationException($"Fixture failure: {phase}");
            return ValueTask.FromResult(result);
        }
    }

    private sealed class AuditSqlFailure : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("INSERT INTO [system].[AuditLogs]", StringComparison.Ordinal))
            {
                var index = command.CommandText.IndexOf("INSERT INTO [system].[AuditLogs]", StringComparison.Ordinal);
                command.CommandText = command.CommandText.Insert(index, "THROW 51002, 'Fixture audit write failed', 1;\n");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class DeadlockCommit(Guid warehouse, Guid product) : DbTransactionInterceptor
    {
        internal TaskCompletionSource<int> Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int? ErrorNumber { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            var sql = Assert.IsType<SqlConnection>(transaction.Connection);
            if (!Waiting.TrySetResult(sql.ServerProcessId)) return result;
            await Resume.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            await using var command = sql.CreateCommand();
            command.Transaction = Assert.IsType<SqlTransaction>(transaction);
            command.CommandText = """
                SET DEADLOCK_PRIORITY LOW;
                DECLARE @balance decimal(18,3);
                SELECT @balance=[Reserved] FROM [inventory].[StockBalances] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_StockBalances))
                WHERE WarehouseId=@warehouse AND ProductId=@product;
                """;
            command.Parameters.AddWithValue("@warehouse", warehouse);
            command.Parameters.AddWithValue("@product", product);
            try
            {
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (SqlException exception)
            {
                ErrorNumber = exception.Number;
                throw;
            }
            return result;
        }
    }
}
