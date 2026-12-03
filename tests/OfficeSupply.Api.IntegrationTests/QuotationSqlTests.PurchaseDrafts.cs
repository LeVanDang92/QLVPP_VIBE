using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Contracts.PurchaseOrders;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Numbering;
using OfficeSupply.Persistence.Outbox;
using OfficeSupply.Persistence.Procurement;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    private const string PoPath = "/api/v1/purchase-orders";

    [Fact]
    public async Task PurchaseDraftApi_CreatesMultipleItemsWithCanonicalReplayAndProtectsCoverage()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        using var client = await fixture.LoginAsync(fixture.Buyer);
        using var anonymous = fixture.Client();
        using var admin = await fixture.LoginAsync(fixture.Admin);
        var key = Guid.NewGuid();
        var csrf = await CsrfAsync(client);
        var body = seed.Body();
        var coveragePath = $"/api/v1/consolidations/shortages?requisitionId={seed.Requisition}";
        var before = await client.GetStringAsync(coveragePath, Token);
        Assert.Contains("\"openPurchase\":\"0.000\"", before);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(PoPath, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(PoPath, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, PoPath, body, null, key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, PoPath, body, csrf)).StatusCode);
        using var created = await SendAsync(client, HttpMethod.Post, PoPath, body, csrf, key);
        var draft = await ReadPoAsync(created, 201);
        Assert.StartsWith("PO-204201-", draft.Number);
        Assert.Equal("Draft", draft.Status);
        Assert.Null(draft.OrderedAt);
        Assert.Equal(2, draft.Items.Count);
        Assert.All(draft.Items.SelectMany(item => item.Allocations ?? []), link =>
        {
            Assert.Equal(("0.000", "0.000"), (link.ReceivedQuantity, link.CancelledQuantity));
            Assert.Equal(7, link.Id.Version);
        });
        Assert.Equal("16.0000", draft.TotalAmount);
        Assert.Equal(draft.Id, Assert.IsType<PurchaseOrderResponse>(await client.GetFromJsonAsync<PurchaseOrderResponse>(
            Assert.IsType<Uri>(created.Headers.Location), Token)).Id);
        var reordered = body with
        {
            Currency = " vnd ",
            Items = body.Items?.Reverse().Select(line => line is null ? null :
            line with { Quantity = "1.500", Allocations = line.Allocations?.Select(row => row is null ? null : row with { Quantity = "1.500" }).ToArray() }).ToArray()
        };
        var replay = await ReadPoAsync(await SendAsync(client, HttpMethod.Post, PoPath, reordered, csrf, key), 201);
        Assert.Equal((draft.Id, draft.Version, draft.Number), (replay.Id, replay.Version, replay.Number));
        await AssertPoConflictAsync(await SendAsync(client, HttpMethod.Post, PoPath, body with { Notes = "Another intent" }, csrf, key),
            "IDEMPOTENCY_CONFLICT");
        var second = await ReadPoAsync(await SendAsync(client, HttpMethod.Post, PoPath, body, csrf, Guid.NewGuid()), 201);
        Assert.NotEqual(draft.Number, second.Number);
        Assert.Equal(before, await client.GetStringAsync(coveragePath, Token));
        var result = Assert.IsType<PurchaseOrderPageResponse>(await client.GetFromJsonAsync<PurchaseOrderPageResponse>(
            $"{PoPath}?supplierId={fixture.Supplier}&warehouseId={seed.Central}&productId={fixture.Product}&status=Draft&from=2042-01-01&to=2042-01-03&search=PO-&pageSize=1", Token));
        Assert.Equal(2, result.TotalCount);
        Assert.Single(result.Items);
        using var schema = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token));
        var paths = schema.RootElement.GetProperty("paths");
        AssertHeaders(paths.GetProperty(PoPath).GetProperty("post"), "X-XSRF-TOKEN", "Idempotency-Key");
        AssertHeaders(paths.GetProperty(PoPath + "/{id}").GetProperty("put"), "X-XSRF-TOKEN", "If-Match");
        AssertHeaders(paths.GetProperty(PoPath + "/{id}/confirm").GetProperty("post"), "X-XSRF-TOKEN", "If-Match", "Idempotency-Key");
        await using var db = fixture.Db();
        var balance = await db.Set<StockBalance>().SingleAsync(row => row.WarehouseId == seed.Central && row.ProductId == fixture.Product, Token);
        Assert.Equal((25m, 0m), (balance.OnHand, balance.Reserved));
        Assert.Equal(2, await db.Set<PurchaseOrder>().CountAsync(order => order.SupplierId == fixture.Supplier, Token));
        Assert.Equal(2, await db.AuditLogs.CountAsync(row => row.ActorId == fixture.Buyer.Id && row.Action == "purchase-order.create", Token));
        Assert.All(await db.AuditLogs.Where(row => row.ActorId == fixture.Buyer.Id && row.Action == "purchase-order.create")
            .Select(row => row.AfterJson).ToArrayAsync(Token), value => Assert.DoesNotContain("UnitPrice", value));
        await RemoveGrantAsync(db, fixture, "quotations.manage");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Post, PoPath, body, csrf, key)).StatusCode);
        await RemoveGrantAsync(db, fixture, "prices.view");
        var redacted = await client.GetStringAsync($"{PoPath}/{draft.Id}", Token);
        Assert.DoesNotContain("unitPrice", redacted);
        Assert.DoesNotContain("totalAmount", redacted);
        Assert.DoesNotContain("quotationItemId", redacted);
    }

    [Fact]
    public async Task PurchaseDraftApi_RejectsInvalidDemandAndValidatesBothPricePaths()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        using var buyer = await fixture.LoginAsync(fixture.Buyer);
        var csrf = await CsrfAsync(buyer);
        var body = seed.Body();
        var line = Assert.IsType<PurchaseOrderLineRequest>(body.Items?[0]);
        async Task CheckAsync(PurchaseOrderDraftRequest request, string expected)
        {
            using var response = await SendAsync(buyer, HttpMethod.Post, PoPath, request, csrf, Guid.NewGuid());
            await AssertPoConflictAsync(response, expected);
        }
        await CheckAsync(body with { Items = [line with { QuotationItemId = null, PriceId = seed.CurrentPrice }] }, "QUOTATION_REQUIRED");
        await CheckAsync(body with { Items = [line with { Allocations = [new(seed.Demand2, "1.5")] }] }, "PO_DEMAND_INELIGIBLE");
        await CheckAsync(body with { Items = [line with { Allocations = [new(seed.Demand1, "1")] }] }, "ALLOCATION_TOTAL_MISMATCH");
        await CheckAsync(body with { Items = [line with { Quantity = "9.001", Allocations = [new(seed.Demand1, "9.001")] }] },
            "ALLOCATION_EXCEEDED");
        await CheckAsync(body with { Items = [line with { QuotationItemId = seed.Quote2 }] }, "PO_SOURCE_INELIGIBLE");
        await CheckAsync(body with { WarehouseId = seed.DepartmentWarehouse }, "PO_MASTER_DATA_INELIGIBLE");
        await CheckAsync(body with { Items = [line with { PriceId = seed.FuturePrice }] }, "PO_PRICE_PREVIEW_CHANGED");

        await using var db = fixture.Db();
        db.Add(new StockReservation(seed.Demand1, seed.Central, 1m, Now, fixture.Buyer.Id));
        var stock = await db.Set<StockBalance>().SingleAsync(row => row.WarehouseId == seed.Central && row.ProductId == fixture.Product, Token);
        stock.Reserve(1m, Now, fixture.Buyer.Id);
        await db.SaveChangesAsync(Token);
        await CheckAsync(body with { Items = [line with { Quantity = "8.001", Allocations = [new(seed.Demand1, "8.001")] }] },
            "ALLOCATION_EXCEEDED");
        var historical = new PurchaseOrderStore(db).StageDraft($"PO-HIST-{Guid.NewGuid():N}"[..26],
            new(fixture.Supplier, seed.Central, "VND", null, null, [new(fixture.Product, 1m, 5m, seed.Quote1)]), Now, fixture.Buyer.Id);
        await db.SaveChangesAsync(Token);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE procurement.PurchaseOrders SET Status=N'Cancelled',OrderedAt={Now} WHERE Id={historical.Id}
            """, Token);
        var prior = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Post, PoPath,
            body with { Items = [line with { QuotationItemId = null, PriceId = seed.CurrentPrice }] }, csrf, Guid.NewGuid()), 201);
        var priced = Assert.Single(prior.Items);
        Assert.Equal(seed.CurrentPrice, priced.PriceId);
        Assert.Equal("5.0000", priced.UnitPrice);
        Assert.Null(priced.QuotationItemId);

        // Move the clock at the next write to test a changed preview without mutating the saved snapshot.
        var input = PurchaseInput(seed, fixture) with { Items = [new(fixture.Product, 1.5m, null, null, [new(seed.Demand1, 1.5m)])] };
        await using var later = fixture.Db();
        var command = new PurchaseOrderChange(fixture.Buyer.Id, "po-price-day", prior.Id, null,
            Convert.FromBase64String(prior.Version), input);
        var laterStore = PurchaseHandler(later, new LifecycleClock(Now.AddDays(1)));
        var conflict = await laterStore.WriteAsync(command, Token);
        Assert.Equal((409, "PO_PRICE_PREVIEW_CHANGED"), (conflict.Status, conflict.Code));
        var selected = await laterStore.WriteAsync(command with
        {
            Draft = input with { Items = [input.Items[0] with { PriceId = seed.FuturePrice }] }
        }, Token);
        Assert.Equal(200, selected.Status);
        Assert.Equal(11m, Assert.Single(Assert.IsType<PurchaseOrderDetail>(selected.Detail).Items).UnitPrice);
    }

    [Fact]
    public async Task PurchaseDraftApi_ReplacesOnlyDraftAndScopesAssignedReadsBeforePaging()
    {
        await using var fixture = await Fixture.CreateAsync(purchaseDrafts: true);
        var seed = await SeedPurchaseAsync(fixture);
        using var buyer = await fixture.LoginAsync(fixture.Buyer);
        var csrf = await CsrfAsync(buyer);
        var body = seed.Body();
        var original = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Post, PoPath, body, csrf, Guid.NewGuid()), 201);
        var coveragePath = $"/api/v1/consolidations/shortages?requisitionId={seed.Requisition}";
        var coverage = await buyer.GetStringAsync(coveragePath, Token);
        var uri = $"{PoPath}/{original.Id}";
        Assert.Equal(428, (int)(await SendAsync(buyer, HttpMethod.Put, uri, body, csrf)).StatusCode);
        var line = Assert.IsType<PurchaseOrderLineRequest>(body.Items?[0]);
        var changed = body with
        {
            Items = [line with { Allocations = [new(seed.Demand1, "1.25"), new(seed.AlternateDemand, "0.25")] }, body.Items?[1]]
        };
        var allocationOnly = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Put, uri, changed, csrf, version: original.Version), 200);
        Assert.NotEqual(original.Version, allocationOnly.Version);
        var updated = await ReadPoAsync(await SendAsync(buyer, HttpMethod.Put, uri,
            changed with { Items = [changed.Items?[0]] }, csrf, version: allocationOnly.Version), 200);
        var existing = Assert.Single(original.Items, item => item.ProductId == fixture.Product);
        var stored = Assert.Single(updated.Items);
        Assert.Equal(existing.Id, stored.Id);
        Assert.Equal(Assert.Single(existing.Allocations ?? []).Id,
            Assert.Single(stored.Allocations ?? [], row => row.RequisitionItemId == seed.Demand1).Id);
        Assert.Equal(2, stored.Allocations?.Count);
        Assert.Equal(coverage, await buyer.GetStringAsync(coveragePath, Token));
        Assert.Equal(HttpStatusCode.PreconditionFailed,
            (await SendAsync(buyer, HttpMethod.Put, uri, body, csrf, version: original.Version)).StatusCode);
        await AssertPoConflictAsync(await SendAsync(buyer, HttpMethod.Put, uri, changed with { WarehouseId = seed.DepartmentWarehouse },
            csrf, version: updated.Version), "PO_HEADER_IMMUTABLE");

        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"""
            INSERT [identity].UserRoles(UserId,RoleId)
            SELECT {fixture.Admin.Id},Id FROM [identity].Roles WHERE NormalizedName=N'WAREHOUSESTAFF'
            """, Token);
        db.Add(new UserWarehouseAssignment(fixture.Admin.Id, seed.Central));
        await db.SaveChangesAsync(Token);
        using var assigned = await fixture.LoginAsync(fixture.Admin);
        Assert.Equal(HttpStatusCode.NotFound, (await assigned.GetAsync(uri, Token)).StatusCode);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE procurement.PurchaseOrders SET Status=N'Confirmed', OrderedAt={Now} WHERE Id={original.Id}
            """, Token);
        try
        {
            var listing = Assert.IsType<PurchaseOrderPageResponse>(await assigned.GetFromJsonAsync<PurchaseOrderPageResponse>(
                $"{PoPath}?supplierId={fixture.Supplier}&pageSize=1", Token));
            Assert.Equal(original.Id, Assert.Single(listing.Items).Id);
            Assert.Equal(1, listing.TotalCount);
            var text = await assigned.GetStringAsync(uri, Token);
            Assert.DoesNotContain("allocations", text);
            Assert.DoesNotContain("notes", text);
            Assert.DoesNotContain("unitPrice", text);
            Assert.DoesNotContain("totalAmount", text);
            var locked = Assert.IsType<PurchaseOrderResponse>(await buyer.GetFromJsonAsync<PurchaseOrderResponse>(uri, Token));
            await AssertPoConflictAsync(await SendAsync(buyer, HttpMethod.Put, uri, changed, csrf, version: locked.Version), "INVALID_STATE");
            await db.Database.ExecuteSqlAsync($"""
            DELETE [identity].UserWarehouseAssignments WHERE UserId={fixture.Admin.Id} AND WarehouseId={seed.Central}
            """, Token);
            Assert.Equal(HttpStatusCode.NotFound, (await assigned.GetAsync(uri, Token)).StatusCode);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE procurement.PurchaseOrders SET Status=N'Draft', OrderedAt=NULL WHERE Id={original.Id}
                """, Token);
        }
    }

    private static async Task<PurchaseOrderResponse> ReadPoAsync(HttpResponseMessage response, int status)
    {
        var json = await response.Content.ReadAsStringAsync(Token);
        Assert.True((int)response.StatusCode == status, $"Expected PO status {status}, got {(int)response.StatusCode}: {json}");
        var result = Assert.IsType<PurchaseOrderResponse>(await response.Content.ReadFromJsonAsync<PurchaseOrderResponse>(Token));
        Assert.Equal($"\"{result.Version}\"", response.Headers.ETag?.Tag);
        return result;
    }

    private static async Task AssertPoConflictAsync(HttpResponseMessage response, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"Expected PO 409, got {(int)response.StatusCode}: {body}");
        using var json = JsonDocument.Parse(body);
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    private static PurchaseOrderHandler PurchaseHandler(OfficeSupplyDbContext db, TimeProvider? clock = null)
    {
        clock ??= new FixedClock();
        var permission = new PermissionReader(db);
        var idempotency = new IdempotencyStore(db);
        var price = new SupplierPriceStore(db, permission, idempotency, new SqlOutboxWriter(db, clock), clock);
        return new(new PurchaseOrderDraftStore(db, new PurchaseOrderStore(db), permission, new SqlDocumentNumberGenerator(db, clock),
            price, idempotency, clock));
    }

    private static PurchaseOrderDraftInput PurchaseInput(PurchaseSeed seed, Fixture fixture) =>
        new(fixture.Supplier, seed.Central, "VND", ValidThrough.AddDays(1), null,
            [new(fixture.Product, 1.5m, seed.Quote1, null, [new(seed.Demand1, 1.5m)])]);

    private static async Task<PurchaseSeed> SeedPurchaseAsync(Fixture fixture, bool scheduleFuturePrice = true)
    {
        await using var db = fixture.Db();
        var code = $"PO-{Guid.NewGuid():N}"[..25];
        var existing = await db.Products.SingleAsync(row => row.Id == fixture.Product, Token);
        var additional = new Product(new(code, "Other item", existing.CategoryId, fixture.Unit, null, 0m), Now, fixture.Buyer.Id);
        var dep = new Department(code, "PO department", Now, fixture.Buyer.Id);
        var otherDep = new Department(code + "-B", "Other PO department", Now, fixture.Buyer.Id);
        var existingPeriods = (await db.OrderCycles.Select(row => row.Code).ToArrayAsync(Token)).ToHashSet();
        var period = Enumerable.Range(0, 12000)
            .Select(offset => new DateOnly(7000, 1, 1).AddMonths(offset).ToString("yyyy-MM", CultureInfo.InvariantCulture))
            .First(code => !existingPeriods.Contains(code));
        var cycle = new OrderCycle(period, Now.AddDays(2), Now, fixture.Buyer.Id);
        var req = new Requisition(code, cycle.Id, dep.Id, fixture.Buyer.Id, null,
            [new(fixture.Product, fixture.Unit, 9m, null), new(additional.Id, fixture.Unit, 8m, null)], Now);
        var other = new Requisition(code + "-B", cycle.Id, otherDep.Id, fixture.Buyer.Id, null,
            [new(fixture.Product, fixture.Unit, 6m, null)], Now);
        req.Submit(fixture.Buyer.Id, fixture.Admin.Id, Now);
        other.Submit(fixture.Buyer.Id, fixture.Admin.Id, Now);
        var warehouse = new Warehouse(code, "Department stock", dep.Id, Now, fixture.Buyer.Id);
        var quote = new Quotation(code, new(fixture.Supplier, ValidThrough, "VND", null,
            [new(fixture.Product, fixture.Unit, 1m, 5m), new(additional.Id, fixture.Unit, 1m, 5m)]), Now, fixture.Buyer.Id);
        Assert.Null(quote.Apply(QuotationAction.Submit, ValidThrough, Now, fixture.Buyer.Id));
        Assert.Null(quote.Apply(QuotationAction.Accept, ValidThrough, Now, fixture.Buyer.Id));
        var quoted1 = Assert.Single(quote.Items, row => row.ProductId == fixture.Product);
        var quoted2 = Assert.Single(quote.Items, row => row.ProductId == additional.Id);
        var current = new SupplierProductPrice(fixture.Supplier, fixture.Product, quoted1.Id, 5m, "VND",
            scheduleFuturePrice ? ValidThrough : ValidThrough.AddDays(-1), Now, fixture.Buyer.Id);
        var future = new SupplierProductPrice(fixture.Supplier, fixture.Product, null, 11m, "VND", ValidThrough.AddDays(1), Now, fixture.Buyer.Id);
        if (scheduleFuturePrice)
        {
            current.CloseAt(ValidThrough.AddDays(1), Now, fixture.Buyer.Id);
            db.Add(future);
        }
        db.AddRange(additional, dep, otherDep, cycle, req, other, warehouse, quote, current,
            req.Approve(fixture.Admin.Id, null, Now), other.Approve(fixture.Admin.Id, null, Now));
        await db.SaveChangesAsync(Token);
        var central = await db.Warehouses.Where(row => row.DepartmentId == null && row.IsActive).Select(row => row.Id).SingleAsync(Token);
        await db.Database.ExecuteSqlAsync($"""
            INSERT inventory.StockBalances(WarehouseId,ProductId,OnHand,Reserved,CreatedAt)
            VALUES({central},{fixture.Product},25,0,{Now})
            """, Token);
        return new(fixture.Supplier, fixture.Product, additional.Id, central, warehouse.Id, req.Id,
            Assert.Single(req.Items, item => item.ProductId == fixture.Product).Id,
            Assert.Single(req.Items, item => item.ProductId == additional.Id).Id, Assert.Single(other.Items).Id,
            quoted1.Id, quoted2.Id, current.Id, future.Id);
    }

    private sealed record PurchaseSeed(Guid Supplier, Guid Product1, Guid Product2, Guid Central, Guid DepartmentWarehouse,
        Guid Requisition, Guid Demand1, Guid Demand2, Guid AlternateDemand, Guid Quote1, Guid Quote2, Guid CurrentPrice, Guid FuturePrice)
    {
        internal PurchaseOrderDraftRequest Body() => new(Supplier, Central, "VND", ValidThrough.AddDays(1), "Initial PO",
            [new(Product1, "1.5", Quote1, null, [new(Demand1, "1.5")]), new(Product2, "1.5", Quote2, null, [new(Demand2, "1.5")])]);
    }
}

