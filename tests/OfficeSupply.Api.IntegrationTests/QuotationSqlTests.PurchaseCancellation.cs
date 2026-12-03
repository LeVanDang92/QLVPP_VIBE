using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    [Fact]
    public async Task PurchaseCancelApi_ValidatesHeadersReasonAndCurrentPriceDisclosure()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        using var buyer = await fixture.LoginAsync(fixture.Buyer);
        using var admin = await fixture.LoginAsync(fixture.Admin);
        var csrf = await CsrfAsync(buyer);
        var draft = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Post, PoPath, seed.Body(), csrf, Guid.NewGuid()), 201);
        var secondDraft = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Post, PoPath, seed.Body(), csrf, Guid.NewGuid()), 201);
        var url = $"{PoPath}/{draft.Id}/cancel";
        var reason = new { reason = "  No longer needed  " };
        var key = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(admin, HttpMethod.Post, url, reason, await CsrfAsync(admin), key, draft.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(buyer, HttpMethod.Post, url, reason, null, key, draft.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(buyer, HttpMethod.Post, url, reason, csrf, version: draft.Version)).StatusCode);
        Assert.Equal(428, (int)(await SendAsync(buyer, HttpMethod.Post, url, reason, csrf, key)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await SendAsync(buyer, HttpMethod.Post, url, reason, csrf, key,
            Convert.ToBase64String(new byte[8]))).StatusCode);
        foreach (var body in new object[] { new { }, new { reason = " " }, new { reason = new string('a', 1001) }, new { reason = "why", status = "Cancelled" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(buyer, HttpMethod.Post, url, body, csrf, key, draft.Version)).StatusCode);

        var cancelled = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Post, url, reason, csrf, key, draft.Version), 200);
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Null(cancelled.OrderedAt);
        Assert.NotEqual(draft.Version, cancelled.Version);
        Assert.Equal(draft.Items.SelectMany(item => item.Allocations ?? []).Select(row => row.Id),
            cancelled.Items.SelectMany(item => item.Allocations ?? []).Select(row => row.Id));
        Assert.All(cancelled.Items.SelectMany(item => item.Allocations ?? []), row => Assert.Equal(("0.000", "0.000"), (row.ReceivedQuantity, row.CancelledQuantity)));
        Assert.Equal("16.0000", cancelled.TotalAmount);

        await AssertPoConflictAsync(await SendAsync(buyer, HttpMethod.Post, url, new { reason = "Other" }, csrf, key, draft.Version), "IDEMPOTENCY_CONFLICT");
        await AssertPoConflictAsync(await SendAsync(buyer, HttpMethod.Post, url, reason, csrf, Guid.NewGuid(), cancelled.Version), "INVALID_STATE");
        using var openApi = JsonDocument.Parse(await buyer.GetStringAsync("/openapi/v1.json", Token));
        AssertHeaders(openApi.RootElement.GetProperty("paths").GetProperty(PoPath + "/{id}/cancel").GetProperty("post"),
            "X-XSRF-TOKEN", "If-Match", "Idempotency-Key");
        await using var db = fixture.Db();
        await RemoveGrantAsync(db, fixture, "quotations.manage");
        var quoteRedacted = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Post, url, new { reason = "No longer needed" },
            csrf, key, draft.Version), 200);
        Assert.All(quoteRedacted.Items, item => Assert.Null(item.QuotationItemId));
        Assert.Equal("16.0000", quoteRedacted.TotalAmount);
        await RemoveGrantAsync(db, fixture, "prices.view");
        var priceRedacted = await SendAsync(buyer, HttpMethod.Post, url, reason, csrf, key, draft.Version);
        var json = await priceRedacted.Content.ReadAsStringAsync(Token);
        Assert.DoesNotContain("unitPrice", json);
        Assert.DoesNotContain("priceId", json);
        Assert.DoesNotContain("lineAmount", json);
        Assert.DoesNotContain("totalAmount", json);
        Assert.Equal(cancelled.Version, (await ReadPoAsync(priceRedacted, 200)).Version);
        var fresh = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Post, $"{PoPath}/{secondDraft.Id}/cancel",
            reason, csrf, Guid.NewGuid(), secondDraft.Version), 200);
        Assert.Null(fresh.TotalAmount);
        Assert.All(fresh.Items, item => Assert.Null(item.UnitPrice));
        await RemoveGrantAsync(db, fixture, "purchase-orders.manage");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(buyer, HttpMethod.Post, url, reason, csrf, key, draft.Version)).StatusCode);

        var audit = await db.AuditLogs.SingleAsync(row => row.Action == "purchase-order.cancel" && row.ResourceId == draft.Id, Token);
        Assert.Equal("No longer needed", audit.Reason);
        Assert.DoesNotContain("UnitPrice", audit.AfterJson);
        Assert.Equal((0m, 0m, 0m, 9m), await ReadCoverageAsync(db, fixture, seed));
        Assert.True(await CancelFixtureAsync(db, seed.Requisition, fixture.Buyer.Id));
        await db.Database.ExecuteSqlAsync($"""
            INSERT [identity].RolePermissions(RoleId,PermissionId,Scope)
            SELECT {fixture.BuyerRole},Id,N'Assigned' FROM [identity].Permissions WHERE [Key]=N'purchase-orders.manage'
            """, Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(buyer, HttpMethod.Post, url, reason,
            csrf, key, draft.Version)).StatusCode);
    }

    [Fact]
    public async Task PurchaseCancelSql_ReleasesExactCoverageAndRetainsFirstPurchaseEvidenceAndSnapshots()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        var input = PurchaseInput(seed, fixture);
        var target = await StageConfirmationAsync(fixture, input with
        {
            Items = [
                input.Items[0] with { Quantity = 3.004m, Allocations = [new(seed.Demand1, 2.003m), new(seed.AlternateDemand, 1.001m)] },
                new(seed.Product2, 1.002m, seed.Quote2, null, [new(seed.Demand2, 1.002m)])
            ]
        });
        var surviving = await StageConfirmationAsync(fixture, input);
        var original = await ConfirmForCancellationAsync(fixture, target);
        await ConfirmForCancellationAsync(fixture, surviving);
        await using var db = fixture.Db();
        Assert.Equal((0m, 0m, 3.503m, 5.497m), await ReadCoverageAsync(db, fixture, seed));
        await db.Database.ExecuteSqlAsync($"""
            UPDATE supplier.Suppliers SET IsActive=0 WHERE Id={fixture.Supplier};
            UPDATE procurement.PurchaseAllocations SET CancelledQuantity=0.001
            WHERE RequisitionItemId={seed.Demand1}
              AND PurchaseOrderItemId IN (SELECT Id FROM procurement.PurchaseOrderItems WHERE PurchaseOrderId={target.Id})
            """, Token);
        Assert.Equal((0m, 0m, 3.502m, 5.498m), await ReadCoverageAsync(db, fixture, seed));

        var result = await PurchaseHandler(db).CancelAsync(CancellationFor(fixture, original.Header), Token);
        Assert.Equal(200, result.Status);
        var cancelled = Assert.IsType<PurchaseOrderDetail>(result.Detail);
        Assert.Equal(PurchaseOrderStatus.Cancelled, cancelled.Header.Status);
        Assert.Equal(original.Header.OrderedAt, cancelled.Header.OrderedAt);
        Assert.Equal(original.Items.Select(row => (row.Id, row.UnitPrice, row.QuotationItemId, row.PriceId)),
            cancelled.Items.Select(row => (row.Id, row.UnitPrice, row.QuotationItemId, row.PriceId)));
        Assert.All(cancelled.Items.SelectMany(row => row.Allocations ?? []), row =>
        {
            Assert.Equal(0m, row.ReceivedQuantity);
            Assert.Equal(row.Quantity, row.CancelledQuantity);
        });
        Assert.Equal((0m, 0m, 1.5m, 7.5m), await ReadCoverageAsync(db, fixture, seed));
        Assert.False(await CancelFixtureAsync(db, seed.Requisition, fixture.Buyer.Id));
        var balance = await db.Set<StockBalance>().AsNoTracking().SingleAsync(row => row.ProductId == seed.Product1, Token);
        Assert.Equal((25m, 0m), (balance.OnHand, balance.Reserved));
        Assert.False(await db.Set<StockMovement>().AnyAsync(row => row.ProductId == seed.Product1, Token));
        Assert.False(await db.Set<StockReservation>().AnyAsync(row => row.RequisitionItemId == seed.Demand1, Token));

        // The cancelled purchase is the only first-purchase evidence for the second product.
        await db.Database.ExecuteSqlAsync($"UPDATE supplier.Suppliers SET IsActive=1 WHERE Id={fixture.Supplier}", Token);
        var later = await PurchaseHandler(db).WriteAsync(new(fixture.Buyer.Id, "history-after-cancel", null, Guid.NewGuid(), null,
            input with { Items = [new(seed.Product2, 1m, null, null, [new(seed.Demand2, 1m)])] }), Token);
        Assert.Equal((409, "PO_EFFECTIVE_PRICE_REQUIRED"), (later.Status, later.Code));
    }

    private static CancelPurchaseOrder CancellationFor(Fixture fixture, PurchaseOrderSummary order) =>
        new(fixture.Buyer.Id, "s58-cancel", order.Id, Guid.NewGuid(), Convert.FromBase64String(order.Version), "Order cancelled by purchaser");

    private static CancelPurchaseOrder CancellationFor(ConfirmPurchaseOrder confirmation) =>
        new(confirmation.Actor, "s58-cancel", confirmation.Id, Guid.NewGuid(), confirmation.Version, "Order cancelled by purchaser");

    private static async Task<PurchaseOrderDetail> ConfirmForCancellationAsync(Fixture fixture, ConfirmPurchaseOrder command)
    {
        await using var db = fixture.Db();
        var response = await PurchaseHandler(db).ConfirmAsync(command, Token);
        Assert.Equal((200, null), (response.Status, response.Code));
        return Assert.IsType<PurchaseOrderDetail>(response.Detail);
    }
}
