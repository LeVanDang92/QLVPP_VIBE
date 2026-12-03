using System.Data.Common;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Fact]
    public async Task PurchaseConfirmSql_ActualPlansSeekDemandAndPriceKeyIndexes()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var confirmation = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        await using (var writer = fixture.Db())
            Assert.Equal(200, (await PurchaseHandler(writer).ConfirmAsync(confirmation, Token)).Status);

        var trace = new StockReservationSqlTests.ShortagePlanTrace();
        await using var db = fixture.Db(trace);
        Assert.Equal((0m, 0m, 1.5m, 7.5m), await ReadCoverageAsync(db, fixture, seed, "shortage"));
        Assert.Equal(3, trace.Commands.Count);
        await using var page = Assert.IsType<SqlCommand>(trace.Page);
        Assert.Contains("OFFSET", page.CommandText, StringComparison.Ordinal);
        Assert.Contains("UNION ALL", page.CommandText, StringComparison.Ordinal);
        Assert.DoesNotContain("[StockBalances]", page.CommandText, StringComparison.Ordinal);

        await using var connection = new SqlConnection(db.Database.GetDbConnection().ConnectionString);
        await connection.OpenAsync(Token);
        await using var settings = connection.CreateCommand();
        settings.CommandText = "SET STATISTICS XML ON;";
        await settings.ExecuteNonQueryAsync(Token);
        await AssertPlanSeekAsync(page, connection, "IX_PurchaseAllocations_RequisitionItemId_PurchaseOrderItemId", resultRows: 1);

        var priceTrace = new PriceKeyPlanTrace();
        await using var priceDb = fixture.Db(priceTrace);
        await SupplierPriceStore.LockPriceKey(priceDb, new(fixture.Supplier, fixture.Product, "VND"))
            .Select(row => row.Id).ToArrayAsync(Token);
        await using var price = Assert.IsType<SqlCommand>(priceTrace.Command);
        await AssertPlanSeekAsync(price, connection, "UX_SupplierProductPrices_KeyDate", resultRows: 2);
    }

    private static async Task AssertPlanSeekAsync(SqlCommand command, SqlConnection connection, string index, int resultRows)
    {
        command.Connection = connection;
        await using var reader = await command.ExecuteReaderAsync(Token);
        for (var row = 0; row < resultRows; row++)
            Assert.True(await reader.ReadAsync(Token));
        Assert.False(await reader.ReadAsync(Token));
        Assert.True(await reader.NextResultAsync(Token));
        Assert.True(await reader.ReadAsync(Token));
        var xml = XDocument.Parse(reader.GetString(0));
        XNamespace ns = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
        var seeker = xml.Descendants(ns + "Object").FirstOrDefault(node => (string?)node.Attribute("Index") == $"[{index}]" &&
            node.Ancestors(ns + "RelOp").FirstOrDefault()?.Attribute("PhysicalOp")?.Value == "Index Seek");
        Assert.NotNull(seeker);
        Console.WriteLine($"S57 PLAN Index Seek [{index}]");
    }

    private sealed class PriceKeyPlanTrace : DbCommandInterceptor
    {
        internal SqlCommand? Command { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command is SqlCommand sql && sql.CommandText.Contains("UX_SupplierProductPrices_KeyDate", StringComparison.Ordinal))
                Command = (SqlCommand)((ICloneable)sql).Clone();
            return ValueTask.FromResult(result);
        }
    }
}
