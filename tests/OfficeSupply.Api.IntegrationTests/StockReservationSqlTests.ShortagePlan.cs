using System.Data.Common;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    [Fact]
    public async Task Shortage_ActualPagePlan_AggregatesWithBoundedSqlAndUsesReservationIndex()
    {
        await using var fixture = await Fixture.CreateAsync();
        await SeedReleaseAsync(fixture);
        await using (var seed = fixture.Db())
        {
            await seed.Database.ExecuteSqlAsync($"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                INSERT INTO [inventory].[StockReservations]
                    (Id,RequisitionItemId,WarehouseId,Quantity,ConsumedQuantity,ReleasedQuantity,CreatedAt)
                SELECT TOP (2048) NEWID(), {fixture.Independent.Id}, {fixture.Warehouse}, 0.001, 0, 0, {Now}
                FROM sys.all_objects a CROSS JOIN sys.all_objects b;
                UPDATE [inventory].[StockBalances] SET Reserved=2.048
                WHERE WarehouseId={fixture.Warehouse} AND ProductId={fixture.Independent.ProductId};
                COMMIT;
                UPDATE STATISTICS [inventory].[StockReservations] [IX_StockReservations_RequisitionItemId_WarehouseId] WITH FULLSCAN;
                """, Token);
        }
        var trace = new ShortagePlanTrace();
        await using var db = fixture.Db(trace);
        var result = await Shortages(db).ListAsync(fixture.Buyer.Id, Query(fixture) with
        {
            RequisitionId = fixture.First.RequisitionId,
            ShortageStatus = "shortage",
            PageSize = 1
        }, Token);
        Assert.NotNull(result.Page);
        Assert.Equal(2, result.Page.TotalCount);
        Assert.Single(result.Page.Items);
        Assert.Equal(3, trace.Commands.Count);
        Assert.All(trace.Commands, text => Assert.DoesNotContain("[StockBalances]", text, StringComparison.Ordinal));
        await using var page = Assert.IsType<SqlCommand>(trace.Page);
        Assert.Contains("SUM(", page.CommandText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OFFSET", page.CommandText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FETCH NEXT", page.CommandText, StringComparison.OrdinalIgnoreCase);

        await using var connection = new SqlConnection(Connection());
        await connection.OpenAsync(Token);
        await using var settings = connection.CreateCommand();
        settings.CommandText = "SET STATISTICS XML ON;";
        await settings.ExecuteNonQueryAsync(Token);
        page.Connection = connection;
        await using var reader = await page.ExecuteReaderAsync(Token);
        Assert.True(await reader.ReadAsync(Token));
        Assert.False(await reader.ReadAsync(Token));
        Assert.True(await reader.NextResultAsync(Token));
        Assert.True(await reader.ReadAsync(Token));
        var plan = XDocument.Parse(reader.GetString(0));
        XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
        var reservationOperators = plan.Descendants(ns + "Object")
            .Where(node => (string?)node.Attribute("Table") == "[StockReservations]").ToArray();
        Assert.NotEmpty(reservationOperators);
        foreach (var entry in reservationOperators)
        {
            var operation = entry.Ancestors(ns + "RelOp").First();
            var reads = operation.Descendants(ns + "RunTimeCountersPerThread").FirstOrDefault();
            Console.WriteLine($"S47 PLAN {operation.Attribute("PhysicalOp")?.Value} {entry.Attribute("Index")?.Value} " +
                $"rows read {reads?.Attribute("ActualRowsRead")?.Value}, logical reads {reads?.Attribute("ActualLogicalReads")?.Value}");
        }
        Assert.Contains(reservationOperators, node => ((string?)node.Attribute("Index"))?.Contains(
            "IX_StockReservations_RequisitionItemId_WarehouseId", StringComparison.Ordinal) == true);
    }

    internal sealed class ShortagePlanTrace : DbCommandInterceptor
    {
        internal List<string> Commands { get; } = [];
        internal SqlCommand? Page { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("[RequisitionItems]", StringComparison.Ordinal))
            {
                Commands.Add(command.CommandText);
                if (command.CommandText.Contains("OFFSET", StringComparison.Ordinal))
                {
                    Page = new SqlCommand(command.CommandText);
                    foreach (var parameter in command.Parameters.Cast<SqlParameter>())
                        Page.Parameters.Add((SqlParameter)((ICloneable)parameter).Clone());
                }
            }
            return ValueTask.FromResult(result);
        }
    }
}
