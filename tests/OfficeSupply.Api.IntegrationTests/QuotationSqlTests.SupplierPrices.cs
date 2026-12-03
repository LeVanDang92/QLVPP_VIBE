using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Contracts.SupplierPrices;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Outbox;
using OfficeSupply.Persistence.Procurement;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    private const string PricesPath = "/api/v1/supplier-prices";

    [Fact]
    public async Task SupplierPriceApi_AuthorizesReadAndWriteIndependentlyAndKeepsReplayPrivate()
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true);
        using var client = await fixture.LoginAsync(fixture.Buyer);
        using var admin = await fixture.LoginAsync(fixture.Admin);
        using var anonymous = fixture.Client();
        var csrf = await CsrfAsync(client);
        var request = new SupplierPriceRequest(fixture.Supplier, fixture.Product, null, "199.1250", ValidThrough, null, " Opening period ");
        var key = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(PricesPath, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(PricesPath, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, PricesPath, request, null, key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, PricesPath, request, csrf)).StatusCode);
        foreach (var invalid in new[]
        {
            request with { Currency = "USD" }, request with { UnitPrice = "0" },
            request with { UnitPrice = "1.00000" }, request with { UnitPrice = "1000000000000000" },
            request with { Reason = "   " }, request with { ProductId = Guid.Empty }
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Post, PricesPath, invalid, csrf, key)).StatusCode);

        using var created = await SendAsync(client, HttpMethod.Post, PricesPath, request, csrf, key);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var price = Assert.IsType<SupplierPriceResponse>(await created.Content.ReadFromJsonAsync<SupplierPriceResponse>(Token));
        Assert.Equal(("VND", "199.1250", ValidThrough), (price.Currency, price.UnitPrice, price.EffectiveFrom));
        Assert.Equal(7, price.Id.Version);
        Assert.Equal($"\"{price.Version}\"", created.Headers.ETag?.Tag);
        var location = Assert.IsType<Uri>(created.Headers.Location);
        Assert.Contains("asOf=2042-01-01", location.ToString());
        var list = Assert.IsType<SupplierPricePageResponse>(await client.GetFromJsonAsync<SupplierPricePageResponse>(location, Token));
        Assert.Equal(price.Id, Assert.Single(list.Items).Id);
        using var same = await SendAsync(client, HttpMethod.Post, PricesPath, request with { Currency = " vnd ", UnitPrice = "199.125" }, csrf, key);
        Assert.Equal(HttpStatusCode.Created, same.StatusCode);
        Assert.Equal(price.Id, (await same.Content.ReadFromJsonAsync<SupplierPriceResponse>(Token))?.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(client, HttpMethod.Post, PricesPath,
            request with { UnitPrice = "199.1251" }, csrf, key)).StatusCode);

        using (var schema = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token)))
            AssertHeaders(schema.RootElement.GetProperty("paths").GetProperty(PricesPath).GetProperty("post"),
                "X-XSRF-TOKEN", "Idempotency-Key");

        await using var db = fixture.Db();
        await RemoveGrantAsync(db, fixture, "prices.view");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(location, Token)).StatusCode);
        using var hidden = await SendAsync(client, HttpMethod.Post, PricesPath, request, csrf, key);
        Assert.Equal(HttpStatusCode.Created, hidden.StatusCode);
        using var hiddenJson = JsonDocument.Parse(await hidden.Content.ReadAsStringAsync(Token));
        Assert.False(hiddenJson.RootElement.TryGetProperty("unitPrice", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Post, PricesPath,
            request with { QuotationItemId = Guid.NewGuid(), EffectiveFrom = ValidThrough.AddDays(1) }, csrf, Guid.NewGuid())).StatusCode);
        using var authored = await SendAsync(client, HttpMethod.Post, PricesPath,
            request with { EffectiveFrom = ValidThrough.AddDays(1), UnitPrice = "200" }, csrf, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, authored.StatusCode);
        using var authoredJson = JsonDocument.Parse(await authored.Content.ReadAsStringAsync(Token));
        Assert.False(authoredJson.RootElement.TryGetProperty("unitPrice", out _));
        await RemoveGrantAsync(db, fixture, "prices.manage");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Post, PricesPath, request, csrf, key)).StatusCode);
    }

    [Fact]
    public async Task SupplierPricePeriods_EnforceBoundariesAndIndependentAcceptedQuotationReference()
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true);
        await using var db = fixture.Db();
        var draft = await ReadyDraftAsync(fixture);
        var item = Assert.Single(draft.Items);
        var quoted = PriceCommand(fixture) with { UnitPrice = item.UnitPrice!.Value, QuotationItemId = item.Id };
        Assert.Equal("PRICE_QUOTATION_INELIGIBLE", (await CreatePriceAsync(fixture, quoted)).Code);
        var submitted = Assert.IsType<QuotationData>((await TransitionAsync(fixture, draft, QuotationAction.Submit)).Data);
        Assert.Equal("PRICE_QUOTATION_INELIGIBLE", (await CreatePriceAsync(fixture, quoted)).Code);
        var accepted = Assert.IsType<QuotationData>((await TransitionAsync(fixture, submitted, QuotationAction.Accept)).Data);
        Assert.Equal(0, await db.Set<SupplierProductPrice>().CountAsync(row => row.SupplierId == fixture.Supplier, Token));
        Assert.Equal("PRICE_QUOTATION_INELIGIBLE", (await CreatePriceAsync(fixture, quoted with { SupplierId = fixture.OtherSupplier })).Code);
        Assert.Equal("PRICE_QUOTATION_INELIGIBLE", (await CreatePriceAsync(fixture, quoted with { UnitPrice = 6m })).Code);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.Products SET UnitOfMeasureId={fixture.OtherUnit} WHERE Id={fixture.Product}", Token);
        Assert.Equal("PRICE_QUOTATION_INELIGIBLE", (await CreatePriceAsync(fixture, quoted)).Code);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.Products SET UnitOfMeasureId={fixture.Unit} WHERE Id={fixture.Product}", Token);
        var afterMidnight = new LifecycleClock(new DateTimeOffset(2042, 1, 1, 17, 0, 0, TimeSpan.Zero));
        var afterExpiry = await PriceStore(db, afterMidnight).CreateAsync(quoted with { EffectiveFrom = ValidThrough.AddDays(1) }, Token);
        Assert.Equal("PRICE_QUOTATION_INELIGIBLE", afterExpiry.Code);
        Assert.Equal("PRICE_BACKDATED", (await CreatePriceAsync(fixture, quoted with { EffectiveFrom = ValidThrough.AddDays(-1) })).Code);
        var first = Assert.IsType<SupplierPriceData>((await CreatePriceAsync(fixture, quoted)).Data);
        Assert.Equal(item.Id, first.QuotationItemId);
        var futureDate = ValidThrough.AddDays(5);
        var future = Assert.IsType<SupplierPriceData>((await CreatePriceAsync(fixture,
            PriceCommand(fixture) with { EffectiveFrom = futureDate, UnitPrice = 100m })).Data);
        Assert.Equal("PRICE_PERIOD_CONFLICT", (await CreatePriceAsync(fixture,
            PriceCommand(fixture) with { EffectiveFrom = futureDate })).Code);
        Assert.Equal("PRICE_PERIOD_CONFLICT", (await CreatePriceAsync(fixture,
            PriceCommand(fixture) with { EffectiveFrom = futureDate.AddDays(-1) })).Code);
        var lookup = PriceStore(db);
        var key = new SupplierPriceKey(fixture.Supplier, fixture.Product, "VND");
        Assert.Null((await lookup.FindEffectiveAsync(fixture.Buyer.Id, key, ValidThrough.AddDays(-1), Token)).Data);
        var before = Assert.IsType<SupplierPriceData>((await lookup.FindEffectiveAsync(fixture.Buyer.Id, key, futureDate.AddDays(-1), Token)).Data);
        Assert.Equal((first.Id, first.UnitPrice, futureDate), (before.Id, before.UnitPrice, before.EffectiveTo));
        Assert.NotEqual(Convert.ToBase64String(first.Version), Convert.ToBase64String(before.Version));
        Assert.Equal(future.Id, (await lookup.FindEffectiveAsync(fixture.Buyer.Id, key, futureDate, Token)).Data?.Id);
        Assert.Equal(future.Id, (await lookup.FindEffectiveAsync(fixture.Buyer.Id, key, futureDate.AddDays(10), Token)).Data?.Id);
        Assert.Null((await lookup.FindEffectiveAsync(fixture.Buyer.Id, key with { Currency = "USD" }, futureDate, Token)).Data);
        Assert.Null((await lookup.FindEffectiveAsync(fixture.Buyer.Id, key with { SupplierId = fixture.OtherSupplier }, futureDate, Token)).Data);
        Assert.Equal(accepted.Header.Version, (await Store(db).FindAsync(fixture.Buyer.Id, draft.Header.Id, Token)).Data?.Header.Version);

        await db.Database.ExecuteSqlAsync($"UPDATE supplier.SupplierProductPrices SET EffectiveTo={futureDate.AddDays(-2)} WHERE Id={first.Id}", Token);
        Assert.Null((await lookup.FindEffectiveAsync(fixture.Buyer.Id, key, futureDate.AddDays(-1), Token)).Data);
        await db.Database.ExecuteSqlAsync($"UPDATE supplier.SupplierProductPrices SET EffectiveTo={futureDate.AddDays(1)} WHERE Id={first.Id}", Token);
        Assert.Equal("PRICE_PERIOD_INCONSISTENT", (await lookup.FindEffectiveAsync(fixture.Buyer.Id, key, futureDate, Token)).Code);
        Assert.Equal("PRICE_PERIOD_INCONSISTENT", (await lookup.ListAsync(fixture.Buyer.Id,
            new(fixture.Supplier, fixture.Product, "VND", null, 1, 25), Token)).Code);
        Assert.Equal("PRICE_PERIOD_INCONSISTENT", (await CreatePriceAsync(fixture,
            PriceCommand(fixture) with { EffectiveFrom = futureDate.AddDays(3) })).Code);
    }

    [Fact]
    public async Task SupplierPriceOutbox_FreezesDeduplicatedRecipientsAndSchedulesFuturePriceWithoutAnAmount()
    {
        await using var fixture = await Fixture.CreateAsync(supplierPrices: true);
        await using var db = fixture.Db();
        var department = new Department("QTN-" + Guid.NewGuid().ToString("N"), "Price QA", Now, null);
        var buyer = await db.Users.SingleAsync(row => row.Id == fixture.Buyer.Id, Token);
        var staff = await db.Users.SingleAsync(row => row.Id == fixture.Admin.Id, Token);
        var staffEmployee = new Employee("E-" + Guid.NewGuid().ToString("N"), "Price recipient", staff.Email!, department, Now, null);
        var buyerEmployee = new Employee("E-" + Guid.NewGuid().ToString("N"), "Purchasing recipient", buyer.Email!, department, Now, null);
        staff.EmployeeId = staffEmployee.Id;
        buyer.EmployeeId = buyerEmployee.Id;
        var period = new DateOnly(7000, 1, 1).AddMonths(Random.Shared.Next(12000)).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var cycle = new OrderCycle(period, Now.AddDays(1), Now, buyer.Id);
        var requisition = new Requisition("QTN-" + Guid.NewGuid().ToString("N")[..20], cycle.Id, department.Id, staff.Id,
            null, [new(fixture.Product, fixture.Unit, 1m, null)], Now.AddDays(-10));
        requisition.Submit(staff.Id, buyer.Id, Now.AddDays(-10));
        var submission = new ApprovalAction(requisition, null);
        db.AddRange(department, staffEmployee, buyerEmployee, cycle, requisition, submission);
        db.AuditLogs.Add(new AuditLog
        {
            Id = submission.Id,
            ActorId = staff.Id,
            Action = "requisitions.submit",
            ResourceType = nameof(Requisition),
            ResourceId = requisition.Id,
            OccurredAt = submission.OccurredAt,
            CorrelationId = "price-notification-fixture",
            AfterJson = JsonSerializer.Serialize(new { SubmittedProductIds = new[] { fixture.Product } })
        });
        await db.SaveChangesAsync(Token);

        var command = PriceCommand(fixture);
        Assert.Equal(201, (await CreatePriceAsync(fixture, command)).Status);
        Assert.Empty(await db.Set<OutboxMessage>().Where(row => row.CreatedBy == buyer.Id).ToArrayAsync(Token));
        var same = command with { IdempotencyKey = Guid.NewGuid(), EffectiveFrom = ValidThrough.AddDays(1) };
        Assert.Equal(201, (await CreatePriceAsync(fixture, same)).Status);
        Assert.Empty(await db.Set<OutboxMessage>().Where(row => row.CreatedBy == buyer.Id).ToArrayAsync(Token));
        var revised = command with { IdempotencyKey = Guid.NewGuid(), EffectiveFrom = ValidThrough.AddDays(2), UnitPrice = 41.4321m };
        var price = Assert.IsType<SupplierPriceData>((await CreatePriceAsync(fixture, revised)).Data);
        var replay = Assert.IsType<SupplierPriceData>((await CreatePriceAsync(fixture, revised)).Data);
        Assert.Equal(price.Id, replay.Id);
        var rows = await db.Set<OutboxMessage>().Where(row => row.CreatedBy == buyer.Id && row.Type == "supplier-price.changed").ToArrayAsync(Token);
        Assert.Contains(rows, row => row.EventKey == $"supplier-price.changed:{price.Id:N}:{buyer.Id:N}");
        Assert.Contains(rows, row => row.EventKey == $"supplier-price.changed:{price.Id:N}:{staff.Id:N}");
        Assert.Single(rows, row => row.EventKey == $"supplier-price.changed:{price.Id:N}:{buyer.Id:N}");
        Assert.All(rows, row =>
        {
            Assert.Equal(new DateTimeOffset(2042, 1, 2, 17, 0, 0, TimeSpan.Zero), row.NextAttemptAt);
            using var payload = JsonDocument.Parse(row.Payload);
            var data = payload.RootElement.GetProperty("data");
            Assert.Equal(fixture.Product, data.GetProperty("productId").GetGuid());
            Assert.False(data.TryGetProperty("unitPrice", out _));
            Assert.DoesNotContain("41.4321", row.Payload);
        });
        var audit = await db.AuditLogs.SingleAsync(row => row.ResourceId == price.Id, Token);
        Assert.DoesNotContain("41.4321", audit.AfterJson!);
    }

    private static async Task RemoveGrantAsync(OfficeSupplyDbContext db, Fixture fixture, string permission) =>
        _ = await db.Database.ExecuteSqlAsync($"""
            DELETE FROM [identity].[RolePermissions] WHERE RoleId={fixture.BuyerRole}
                AND PermissionId IN (SELECT Id FROM [identity].[Permissions] WHERE [Key]={permission})
            """, Token);

    private static SupplierPriceStore PriceStore(OfficeSupplyDbContext db, TimeProvider? clock = null)
    {
        clock ??= new FixedClock();
        return new(db, new PermissionReader(db), new IdempotencyStore(db), new SqlOutboxWriter(db, clock), clock);
    }

    private static CreateSupplierPrice PriceCommand(Fixture fixture) =>
        new(fixture.Buyer.Id, "supplier-price-fixture", Guid.NewGuid(), fixture.Supplier, fixture.Product, "VND",
            23.4567m, ValidThrough, null, "Validated price");

    private static async Task<SupplierPriceResult> CreatePriceAsync(Fixture fixture, CreateSupplierPrice command)
    {
        await using var db = fixture.Db();
        return await PriceStore(db).CreateAsync(command, Token);
    }
}
