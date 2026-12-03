using System.Net;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Inventory;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Fact]
    public async Task PurchaseConfirmApi_RequiresCurrentHeadersAndAuthorizationAndActivatesExactCoverage()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        using var buyer = await fixture.LoginAsync(fixture.Buyer);
        using var admin = await fixture.LoginAsync(fixture.Admin);
        var csrf = await CsrfAsync(buyer);
        var original = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Post, PoPath, seed.Body(), csrf, Guid.NewGuid()), 201);
        var url = $"{PoPath}/{original.Id}/confirm";
        var key = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfirmHttpAsync(admin, url, await CsrfAsync(admin), key, original.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmHttpAsync(buyer, url, null, key, original.Version)).StatusCode);
        Assert.Equal(428, (int)(await ConfirmHttpAsync(buyer, url, csrf, key, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmHttpAsync(buyer, url, csrf, null, original.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(buyer, HttpMethod.Post, url,
            new { status = "Confirmed", unitPrice = "0.0001" }, csrf, key, original.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ConfirmHttpAsync(buyer, url, csrf, key,
            Convert.ToBase64String(new byte[8]))).StatusCode);

        var confirmed = await ReadPoAsync(await ConfirmHttpAsync(buyer, url, csrf, key, original.Version), 200);
        Assert.Equal("Confirmed", confirmed.Status);
        Assert.Equal(Now, confirmed.OrderedAt);
        Assert.NotEqual(original.Version, confirmed.Version);
        Assert.Equal((original.Id, original.Number, original.TotalAmount), (confirmed.Id, confirmed.Number, confirmed.TotalAmount));
        Assert.Equal(original.Items.Select(row => (row.Id, row.UnitPrice)), confirmed.Items.Select(row => (row.Id, row.UnitPrice)));
        Assert.Equal(original.Items.SelectMany(row => row.Allocations ?? []).Select(row => row.Id),
            confirmed.Items.SelectMany(row => row.Allocations ?? []).Select(row => row.Id));
        var replay = await ReadPoAsync(await ConfirmHttpAsync(buyer, url, csrf, key, original.Version), 200);
        Assert.Equal(confirmed.Version, replay.Version);
        await AssertPoConflictAsync(await ConfirmHttpAsync(buyer, url, csrf, key, confirmed.Version), "IDEMPOTENCY_CONFLICT");
        await AssertPoConflictAsync(await ConfirmHttpAsync(buyer, url, csrf, Guid.NewGuid(), confirmed.Version), "INVALID_STATE");
        await AssertPoConflictAsync(await SendAsync(buyer, HttpMethod.Put, $"{PoPath}/{confirmed.Id}", seed.Body(), csrf,
            version: confirmed.Version), "INVALID_STATE");

        await using var db = fixture.Db();
        var audit = await db.AuditLogs.SingleAsync(row => row.ResourceId == confirmed.Id && row.Action == "purchase-order.confirm", Token);
        Assert.Contains("UnitPrice", audit.AfterJson);
        var auditPage = await admin.GetStringAsync($"/api/v1/audit-logs?search={Uri.EscapeDataString(audit.CorrelationId)}", Token);
        Assert.Contains(audit.Id.ToString(), auditPage);
        Assert.DoesNotContain("UnitPrice", auditPage);
        Assert.DoesNotContain("TotalAmount", auditPage);
        var coverage = await ReadCoverageAsync(db, fixture, seed);
        Assert.Equal((0m, 0m, 1.5m, 7.5m), coverage);
        var stock = await db.Set<StockBalance>().AsNoTracking()
            .SingleAsync(row => row.ProductId == seed.Product1 && row.WarehouseId == seed.Central, Token);
        Assert.Equal((25m, 0m), (stock.OnHand, stock.Reserved));
        Assert.False(await db.Set<StockMovement>().AnyAsync(row => row.ProductId == seed.Product1, Token));
        Assert.False(await db.Set<StockReservation>().AnyAsync(row => row.RequisitionItemId == seed.Demand1, Token));
        await RemoveGrantAsync(db, fixture, "quotations.manage");
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfirmHttpAsync(buyer, url, csrf, key, original.Version)).StatusCode);
        await RemoveGrantAsync(db, fixture, "prices.view");
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfirmHttpAsync(buyer, url, csrf, key, original.Version)).StatusCode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PurchaseConfirmSql_FlushFailureRollsBackAllEffects(int flush)
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var command = await StageConfirmationAsync(fixture, input with
        {
            Items = [input.Items[0], new(seed.Product2, 2m, seed.Quote2, null, [new(seed.Demand2, 2m)])]
        });
        await using (var failing = fixture.Db(new FailAfterSave(flush)))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PurchaseHandler(failing).ConfirmAsync(command, Token));
            Assert.Equal(FailAfterSave.Message, error.Message);
        }

        await using var db = fixture.Db();
        var order = await db.Set<PurchaseOrder>().AsNoTracking().SingleAsync(row => row.Id == command.Id, Token);
        Assert.Equal(PurchaseOrderStatus.Draft, order.Status);
        Assert.Null(order.OrderedAt);
        Assert.False(await db.AuditLogs.AnyAsync(row => row.ResourceId == order.Id && row.Action == "purchase-order.confirm", Token));
        Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == fixture.Buyer.Id &&
            row.Operation == "purchase-order.confirm", Token));
        Assert.Equal((0m, 0m, 0m, 9m), await ReadCoverageAsync(db, fixture, seed));
        Assert.Equal(200, (await PurchaseHandler(db).ConfirmAsync(command, Token)).Status);
    }

    [Fact]
    public async Task PurchaseConfirmSql_HistoricalDependencyRemainsAfterOutstandingAllocationReachesZero()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var confirmation = await StageConfirmationAsync(fixture, PurchaseInput(seed, fixture));
        await using (var writer = fixture.Db())
            Assert.Equal(200, (await PurchaseHandler(writer).ConfirmAsync(confirmation, Token)).Status);

        // Emulate a future cancelled order with no outstanding allocation.
        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"""
            UPDATE a SET CancelledQuantity=a.Quantity
            FROM procurement.PurchaseAllocations a
            JOIN procurement.PurchaseOrderItems i ON i.Id=a.PurchaseOrderItemId
            WHERE i.PurchaseOrderId={confirmation.Id};
            UPDATE procurement.PurchaseOrders SET Status=N'Cancelled' WHERE Id={confirmation.Id};
            """, Token);
        Assert.Equal((0m, 0m, 0m, 9m), await ReadCoverageAsync(db, fixture, seed));
        Assert.False(await CancelFixtureAsync(db, seed.Requisition, fixture.Buyer.Id));
    }

    private static async Task<HttpResponseMessage> ConfirmHttpAsync(HttpClient client, string path, string? csrf, Guid? key, string? version)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (csrf is not null) request.Headers.Add("X-XSRF-TOKEN", csrf);
        if (key is not null) request.Headers.Add("Idempotency-Key", key.Value.ToString("D"));
        if (version is not null) request.Headers.IfMatch.ParseAdd($"\"{version}\"");
        return await client.SendAsync(request, Token);
    }

    private static async Task<ConfirmPurchaseOrder> StageConfirmationAsync(Fixture fixture, PurchaseOrderDraftInput draft)
    {
        await using var db = fixture.Db();
        var created = await PurchaseHandler(db).WriteAsync(new(fixture.Buyer.Id, "s57-draft", null, Guid.NewGuid(), null, draft), Token);
        Assert.Equal((201, null), (created.Status, created.Code));
        var order = Assert.IsType<PurchaseOrderDetail>(created.Detail).Header;
        return new(fixture.Buyer.Id, "s57-confirm", order.Id, Guid.NewGuid(), Convert.FromBase64String(order.Version));
    }

    private static async Task<(decimal Fulfilled, decimal Held, decimal Open, decimal Shortage)> ReadCoverageAsync(
        OfficeSupplyDbContext db, Fixture fixture, PurchaseSeed seed, string status = "all")
    {
        var result = await new ShortageQueries(db, new PermissionReader(db)).ListAsync(fixture.Buyer.Id,
            new(null, null, seed.Product1, seed.Requisition, status, "requisitionNumber", 1, 20), Token);
        Assert.Equal((200, null), (result.Status, result.Code));
        var row = Assert.Single(Assert.IsType<AdministrationPage<ShortageLine>>(result.Page).Items);
        return (row.Coverage.Fulfilled, row.Coverage.Reserved, row.Coverage.OpenPurchase, row.Shortage);
    }

    private static StockReservationStore ReservationStore(OfficeSupplyDbContext db) =>
        new(db, new PermissionReader(db), new IdempotencyStore(db), new FixedClock());

    private static CreateStockReservation ReservationCommand(Fixture fixture, PurchaseSeed seed, decimal quantity) =>
        new(fixture.Buyer.Id, "s57-reserve", Guid.NewGuid(), seed.Demand1, seed.Central, quantity);
}
