using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Fact]
    public async Task VendorExportApi_UsesConfirmedValuesHistoricalUnitAndSafeVendorProjection()
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true, purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture, scheduleFuturePrice: false);
        var draft = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var confirmed = await ConfirmForCancellationAsync(fixture, draft);
        using var buyer = await fixture.LoginAsync(fixture.Buyer);
        var route = $"{PoPath}/{draft.Id}/vendor-list";
        await using var db = fixture.Db();
        var market = await PriceStore(db).CreateAsync(PriceCommand(fixture) with { UnitPrice = 78.4321m }, Token);
        Assert.Equal(201, market.Status);

        var suppliedName = "NCC có dấu, cần \"giao\"";
        var productName = "\t=1+1,\"Thử\"\r\nHàng";
        var historicalUnit = await db.UnitsOfMeasure.Where(row => row.Id == fixture.Unit).Select(row => row.Code).SingleAsync(Token);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE supplier.Suppliers SET Name={suppliedName} WHERE Id={fixture.Supplier};
            UPDATE catalog.Products SET Name={productName}, UnitOfMeasureId={fixture.OtherUnit} WHERE Id={seed.Product1};
            """, Token);
        var auditBefore = await db.AuditLogs.CountAsync(row => row.ActorId == fixture.Buyer.Id, Token);
        using var response = await buyer.GetAsync(route, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(confirmed.Header.Number + ".csv", response.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var bytes = await response.Content.ReadAsByteArrayAsync(Token);
        Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, bytes[..3]);
        var csv = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"NCC có dấu, cần \"\"giao\"\"\"", csv);
        Assert.Contains("\"'\t=1+1,\"\"Thử\"\"\r\nHàng\"", csv);
        Assert.Contains("2042-01-01,2042-01-02", csv);
        Assert.Contains($"\"{historicalUnit}\",1.500,5.0000,VND,8.0000,8.0000", csv);
        Assert.DoesNotContain("78.4321", csv);
        Assert.DoesNotContain(seed.Demand1.ToString(), csv);
        Assert.DoesNotContain(seed.Requisition.ToString(), csv);
        Assert.DoesNotContain("Allocation", csv);
        Assert.DoesNotContain("Department", csv);
        Assert.DoesNotContain("Other item", csv);
        Assert.Equal(auditBefore, await db.AuditLogs.CountAsync(row => row.ActorId == fixture.Buyer.Id, Token));
        var persisted = await PurchaseHandler(db).FindAsync(fixture.Buyer.Id, draft.Id, Token);
        Assert.Equal(confirmed.Header.Version, persisted.Detail?.Header.Version);
        Assert.Equal((0m, 0m, 1.5m, 7.5m), await ReadCoverageAsync(db, fixture, seed));
        var stock = await db.Set<StockBalance>().SingleAsync(row => row.ProductId == seed.Product1, Token);
        Assert.Equal((25m, 0m), (stock.OnHand, stock.Reserved));
        using var openApi = JsonDocument.Parse(await buyer.GetStringAsync("/openapi/v1.json", Token));
        var csvSchema = openApi.RootElement.GetProperty("paths").GetProperty(PoPath + "/{id}/vendor-list")
            .GetProperty("get").GetProperty("responses").GetProperty("200").GetProperty("content")
            .GetProperty("text/csv").GetProperty("schema");
        Assert.Equal("binary", csvSchema.GetProperty("format").GetString());
    }

    [Fact]
    public async Task VendorExportApi_RejectsAnonymousAdminAssignedAndRevokedPriceAccess()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var draft = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        await ConfirmForCancellationAsync(fixture, draft);
        var path = $"{PoPath}/{draft.Id}/vendor-list";
        using var anonymous = fixture.Client();
        using var admin = await fixture.LoginAsync(fixture.Admin);
        using var buyer = await fixture.LoginAsync(fixture.Buyer);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(path, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await buyer.GetAsync($"{PoPath}/{Guid.NewGuid()}/vendor-list", Token)).StatusCode);
        await using var db = fixture.Db();
        await RemoveGrantAsync(db, fixture, "prices.view");
        using var forbidden = await buyer.GetAsync(path, Token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Null(forbidden.Content.Headers.ContentDisposition);
        await db.Database.ExecuteSqlAsync($"""
            INSERT [identity].RolePermissions(RoleId,PermissionId,Scope)
            SELECT {fixture.BuyerRole},Id,N'All' FROM [identity].Permissions WHERE [Key]=N'prices.view';
            """, Token);
        await RemoveGrantAsync(db, fixture, "purchase-orders.view");
        await db.Database.ExecuteSqlAsync($"""
            INSERT [identity].RolePermissions(RoleId,PermissionId,Scope)
            SELECT {fixture.BuyerRole},Id,N'Assigned' FROM [identity].Permissions WHERE [Key]=N'purchase-orders.view';
            """, Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync(path, Token)).StatusCode);
    }

    [Fact]
    public async Task VendorExportSql_EnforcesStateAndRequiresOneHistoricalUnit()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var draft = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0] with { Allocations = [new(seed.Demand1, 1m), new(seed.AlternateDemand, 0.5m)] }]
        });
        await using (var reader = fixture.Db())
        {
            var blocked = await PurchaseHandler(reader).ReadVendorOrderAsync(fixture.Buyer.Id, draft.Id, Token);
            Assert.Equal((409, "PO_EXPORT_INELIGIBLE"), (blocked.Status, blocked.Code));
        }
        var confirmed = await ConfirmForCancellationAsync(fixture, draft);
        await using var db = fixture.Db();
        foreach (var status in new[] { "Confirmed", "PartiallyReceived", "Received", "Closed", "Cancelled" })
        {
            await db.Database.ExecuteSqlAsync($"UPDATE procurement.PurchaseOrders SET Status={status} WHERE Id={draft.Id}", Token);
            var export = await PurchaseHandler(db).ReadVendorOrderAsync(fixture.Buyer.Id, draft.Id, Token);
            Assert.Equal(status == "Cancelled" ? 409 : 200, export.Status);
        }
        await db.Database.ExecuteSqlAsync($"""
            UPDATE procurement.PurchaseOrders SET Status=N'Confirmed' WHERE Id={draft.Id};
            UPDATE procurement.RequisitionItems SET UnitOfMeasureId={fixture.OtherUnit} WHERE Id={seed.AlternateDemand};
            """, Token);
        var inconsistent = await PurchaseHandler(db).ReadVendorOrderAsync(fixture.Buyer.Id, draft.Id, Token);
        Assert.Equal((409, "PO_EXPORT_DATA_INCONSISTENT"), (inconsistent.Status, inconsistent.Code));
        Assert.Equal(confirmed.Header.Number, (await PurchaseHandler(db).FindAsync(fixture.Buyer.Id, draft.Id, Token)).Detail?.Header.Number);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VendorExportSql_SerializesCommittedReadWithCancellation(bool readFirst)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var draft = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        var order = await ConfirmForCancellationAsync(fixture, draft);
        var cancellation = CancellationFor(fixture, order.Header);
        VendorOrderExport.Result export;
        PurchaseOrderResult cancelled;
        if (readFirst)
            (export, cancelled) = await RacePurchaseAsync(fixture,
                db => PurchaseHandler(db).ReadVendorOrderAsync(fixture.Buyer.Id, draft.Id, Token),
                db => PurchaseHandler(db).CancelAsync(cancellation, Token));
        else
            (cancelled, export) = await RacePurchaseAsync(fixture,
                db => PurchaseHandler(db).CancelAsync(cancellation, Token),
                db => PurchaseHandler(db).ReadVendorOrderAsync(fixture.Buyer.Id, draft.Id, Token));
        Assert.Equal(200, cancelled.Status);
        Assert.Equal(readFirst ? (200, null) : (409, "PO_EXPORT_INELIGIBLE"), (export.Status, export.Code));
        if (readFirst) Assert.Equal(1.5m, Assert.Single(Assert.IsType<VendorOrderExport>(export.Order).Lines).Quantity);
        await using var observer = fixture.Db();
        Assert.Equal(PurchaseOrderStatus.Cancelled, await observer.Set<PurchaseOrder>().Where(row => row.Id == draft.Id)
            .Select(row => row.Status).SingleAsync(Token));
    }

    [Fact]
    public async Task VendorExportApi_RejectsOversizedOrdersWithoutReturningPartialContent()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var draft = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        await ConfirmForCancellationAsync(fixture, draft);
        var prefix = "VE-" + Guid.NewGuid().ToString("N")[..12];
        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"""
            DECLARE @category uniqueidentifier = (SELECT CategoryId FROM catalog.Products WHERE Id={fixture.Product});
            DECLARE @products TABLE (Id uniqueidentifier, Code nvarchar(50));
            INSERT @products
            SELECT TOP (10001) NEWID(), {prefix} + '-' + CONVERT(nvarchar(10), ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id))
            FROM sys.all_objects a CROSS JOIN sys.all_objects b;
            INSERT catalog.Products(Id,Code,Name,CategoryId,UnitOfMeasureId,MinimumStockLevel,IsActive,CreatedAt)
            SELECT Id,Code,N'Row limit fixture',@category,{fixture.Unit},0,1,{Now} FROM @products;
            INSERT procurement.PurchaseOrderItems(Id,PurchaseOrderId,ProductId,Quantity,UnitPrice,CreatedAt)
            SELECT NEWID(),{draft.Id},Id,1,1,{Now} FROM @products;
            """, Token);
        using var buyer = await fixture.LoginAsync(fixture.Buyer);
        using var response = await buyer.GetAsync($"{PoPath}/{draft.Id}/vendor-list", Token);
        await AssertPoConflictAsync(response, "PO_EXPORT_LIMIT_EXCEEDED");
        Assert.Null(response.Content.Headers.ContentDisposition);
    }
}
