using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Quotations;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Numbering;
using OfficeSupply.Persistence.Procurement;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    private const string Path = "/api/v1/quotations";
    private static readonly DateTimeOffset Now = new(2041, 12, 31, 18, 0, 0, TimeSpan.Zero);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Api_AuthorizesFiltersValidatesDecimalsAndRedactsPriceAfterRevocation()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var anonymous = fixture.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Path, Token)).StatusCode);
        using var admin = await fixture.LoginAsync(fixture.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(Path, Token)).StatusCode);
        using var buyer = await fixture.LoginAsync(fixture.Buyer);
        var csrf = await CsrfAsync(buyer);
        var key = Guid.NewGuid();
        var body = fixture.Body();
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(buyer, HttpMethod.Post, Path, body, null, key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(buyer, HttpMethod.Post, Path, body, csrf)).StatusCode);
        foreach (var invalid in new[]
        {
            body with { Currency = "USD" }, body with { SupplierId = Guid.NewGuid() },
            body with { Items = [body.Items![0], body.Items[0]] },
            body with { Items = [new(fixture.Product, "1.0000", "1")] },
            body with { Items = [new(fixture.Product, "1", "999999999999999.99999")] },
            body with { Items = [new(fixture.Product, "1", "1000000000000000")] },
            body with { Items = [new(fixture.Product, "1", "0")] },
            body with { Items = [new(Guid.NewGuid(), "1", "1")] }
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(buyer, HttpMethod.Post, Path, invalid, csrf, key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(buyer, HttpMethod.Post, Path, new
        {
            body.SupplierId,
            body.ValidUntil,
            body.Items,
            Status = "Accepted"
        }, csrf, key)).StatusCode);

        using var created = await SendAsync(buyer, HttpMethod.Post, Path, body, csrf, key);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var quote = await ReadAsync(created);
        Assert.StartsWith("QTN-204201-", quote.Number);
        Assert.Equal("Draft", quote.Status);
        Assert.Equal("VND", quote.Currency);
        Assert.Equal(7, quote.Id.Version);
        Assert.EndsWith($"/{quote.Id}", created.Headers.Location?.ToString());
        Assert.Equal($"\"{quote.Version}\"", created.Headers.ETag?.Tag);
        var item = Assert.Single(quote.Items);
        Assert.Equal(("1.125", "999999999999999.9999", fixture.Unit), (item.Quantity, item.UnitPrice, item.UnitOfMeasureId));
        using var replay = await SendAsync(buyer, HttpMethod.Post, Path, body with { Currency = " vnd " }, csrf, key);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(quote.Id, (await ReadAsync(replay)).Id);
        Assert.Equal(HttpStatusCode.Conflict,
            (await SendAsync(buyer, HttpMethod.Post, Path, body with { Notes = "Other intent" }, csrf, key)).StatusCode);

        var dated = $"{Path}?supplierId={fixture.Supplier}&productId={fixture.Product}&status=Draft&from=2030-01-01&to=2030-01-02&pageSize=1&search={quote.Number}";
        var list = Assert.IsType<QuotationPageResponse>(await buyer.GetFromJsonAsync<QuotationPageResponse>(dated, Token));
        Assert.Equal(1, list.TotalCount);
        Assert.Equal(quote.Id, Assert.Single(list.Items).Id);
        var excluded = Assert.IsType<QuotationPageResponse>(await buyer.GetFromJsonAsync<QuotationPageResponse>(
            $"{Path}?supplierId={fixture.Supplier}&to=2030-01-01", Token));
        Assert.Equal(0, excluded.TotalCount);
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.GetAsync($"{Path}?from=2030-01-02&to=2030-01-01", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await buyer.GetAsync($"{Path}/{Guid.NewGuid()}", Token)).StatusCode);

        using (var schema = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token)))
        {
            var paths = schema.RootElement.GetProperty("paths");
            AssertHeaders(paths.GetProperty(Path).GetProperty("post"), "X-XSRF-TOKEN", "Idempotency-Key");
            AssertHeaders(paths.GetProperty(Path + "/{id}").GetProperty("put"), "X-XSRF-TOKEN", "If-Match");
            Assert.True(paths.GetProperty(Path).GetProperty("get").GetProperty("responses").TryGetProperty("200", out _));
        }

        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"DELETE FROM [identity].[RolePermissions] WHERE RoleId={fixture.BuyerRole} AND PermissionId IN (SELECT Id FROM [identity].[Permissions] WHERE [Key]=N'prices.view')", Token);
        using var after = JsonDocument.Parse(await buyer.GetStringAsync($"{Path}/{quote.Id}", Token));
        Assert.False(after.RootElement.GetProperty("items")[0].TryGetProperty("unitPrice", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(buyer, HttpMethod.Post, Path, body, csrf, key)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(buyer, HttpMethod.Put, $"{Path}/{quote.Id}", body, csrf, version: quote.Version)).StatusCode);
        await db.Database.ExecuteSqlAsync($"UPDATE [identity].[RolePermissions] SET Scope=N'Department' WHERE RoleId={fixture.BuyerRole}", Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync(Path, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.GetAsync($"{Path}/{quote.Id}", Token)).StatusCode);
        Assert.Equal(1, await db.Set<Quotation>().CountAsync(row => row.CreatedBy == fixture.Buyer.Id, Token));
        var audit = await db.AuditLogs.SingleAsync(row => row.ResourceId == quote.Id, Token);
        Assert.DoesNotContain("999999999999999", audit.AfterJson ?? "");
    }

    [Fact]
    public async Task Edits_KeepLineAndCreationIdentityAdvanceVersionAndEnforceCurrentEligibility()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var client = await fixture.LoginAsync(fixture.Buyer);
        var csrf = await CsrfAsync(client);
        var body = fixture.Body();
        using var created = await SendAsync(client, HttpMethod.Post, Path, body, csrf, Guid.NewGuid());
        var quote = await ReadAsync(created);
        var uri = $"{Path}/{quote.Id}";
        var item = Assert.Single(quote.Items);
        var changed = body with { Items = [new(fixture.Product, "2.500", "8")] };
        Assert.Equal(428, (int)(await SendAsync(client, HttpMethod.Put, uri, changed, csrf)).StatusCode);
        var results = await Task.WhenAll(
            SendAsync(client, HttpMethod.Put, uri, changed, csrf, version: quote.Version),
            SendAsync(client, HttpMethod.Put, uri, changed, csrf, version: quote.Version));
        var winner = Assert.Single(results, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.PreconditionFailed);
        var updated = await ReadAsync(winner);
        Assert.Equal($"\"{updated.Version}\"", winner.Headers.ETag?.Tag);
        Assert.NotEqual(quote.Version, updated.Version);
        Assert.Equal((quote.Number, quote.CreatedAt, item.Id), (updated.Number, updated.CreatedAt, Assert.Single(updated.Items).Id));

        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.Products SET UnitOfMeasureId={fixture.OtherUnit} WHERE Id={fixture.Product}", Token);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Put, uri,
            changed with { Items = [new(fixture.Product, "2.501", "8")] }, csrf, version: updated.Version)).StatusCode);
        using var retained = await SendAsync(client, HttpMethod.Put, uri,
            changed with { SupplierId = fixture.OtherSupplier }, csrf, version: updated.Version);
        Assert.Equal(HttpStatusCode.OK, retained.StatusCode);
        var kept = await ReadAsync(retained);
        Assert.Equal((fixture.OtherSupplier, item.Id, fixture.Unit), (kept.SupplierId, kept.Items[0].Id, kept.Items[0].UnitOfMeasureId));

        await db.Database.ExecuteSqlAsync($"UPDATE supplier.Suppliers SET IsActive=0 WHERE Id={fixture.Supplier}", Token);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Put, uri,
            changed with { Items = [] }, csrf, version: kept.Version)).StatusCode);
        using var removed = await SendAsync(client, HttpMethod.Put, uri,
            changed with { SupplierId = fixture.OtherSupplier, Items = [] }, csrf, version: kept.Version);
        var empty = await ReadAsync(removed);
        Assert.Empty(empty.Items);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.UnitsOfMeasure SET IsActive=0 WHERE Id={fixture.OtherUnit}", Token);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Put, uri,
            changed with { SupplierId = fixture.OtherSupplier }, csrf, version: empty.Version)).StatusCode);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.UnitsOfMeasure SET IsActive=1 WHERE Id={fixture.OtherUnit}", Token);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.Products SET IsActive=0 WHERE Id={fixture.Product}", Token);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, HttpMethod.Put, uri,
            changed with { SupplierId = fixture.OtherSupplier }, csrf, version: empty.Version)).StatusCode);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.Products SET IsActive=1 WHERE Id={fixture.Product}", Token);
        using var readded = await SendAsync(client, HttpMethod.Put, uri,
            changed with { SupplierId = fixture.OtherSupplier }, csrf, version: empty.Version);
        var final = await ReadAsync(readded);
        Assert.Equal(fixture.OtherUnit, Assert.Single(final.Items).UnitOfMeasureId);
        Assert.NotEqual(item.Id, final.Items[0].Id);

        await db.Database.ExecuteSqlAsync($"UPDATE supplier.Quotations SET Status=N'Submitted' WHERE Id={quote.Id}", Token);
        using var read = await client.GetAsync(uri, Token);
        var submitted = await ReadAsync(read);
        Assert.Equal("Submitted", submitted.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(client, HttpMethod.Put, uri,
            changed with { SupplierId = fixture.OtherSupplier, Items = [] }, csrf, version: submitted.Version)).StatusCode);
        using var still = await client.GetAsync(uri, Token);
        Assert.Equal(final.Items[0], Assert.Single((await ReadAsync(still)).Items));
    }

    [Fact]
    public async Task Sql_ConcurrentIntentsAndFailuresPreserveNumberAuditAndAggregate()
    {
        await using var fixture = await Fixture.CreateAsync();
        var shared = fixture.Command();
        var results = await Task.WhenAll(RunAsync(shared), RunAsync(shared), RunAsync(fixture.Command()));
        Assert.All(results, result => Assert.Equal(201, result.Status));
        var a = Assert.IsType<QuotationData>(results[0].Data);
        var duplicate = Assert.IsType<QuotationData>(results[1].Data);
        var b = Assert.IsType<QuotationData>(results[2].Data);
        Assert.Equal(a.Header.Id, duplicate.Header.Id);
        Assert.NotEqual(a.Header.Number, b.Header.Number);
        await using var observer = fixture.Db();
        Assert.True(await RequisitionCancellationBoundary.SupportsReservationsAsync(observer, Token));
        Assert.Equal(2, await observer.Set<Quotation>().CountAsync(row => row.CreatedBy == fixture.Buyer.Id, Token));
        Assert.Equal(2, await observer.AuditLogs.CountAsync(row => row.ActorId == fixture.Buyer.Id, Token));
        Assert.Equal(2, await observer.Set<IdempotencyRecord>().CountAsync(row => row.UserId == fixture.Buyer.Id, Token));
        var sequence = await CounterAsync(observer);
        await using (var failing = fixture.Db(new FailAfterSave(2)))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Store(failing).WriteAsync(fixture.Command(), Token));
            Assert.Equal(FailAfterSave.Message, error.Message);
        }
        Assert.Equal(sequence, await CounterAsync(observer));
        Assert.Equal(2, await observer.Set<Quotation>().CountAsync(row => row.CreatedBy == fixture.Buyer.Id, Token));
        Assert.Equal(2, await observer.AuditLogs.CountAsync(row => row.ActorId == fixture.Buyer.Id, Token));
        Assert.Equal(2, await observer.Set<IdempotencyRecord>().CountAsync(row => row.UserId == fixture.Buyer.Id, Token));
        await using (var failing = fixture.Db(new FailAfterSave(1)))
        {
            var update = shared with
            {
                Id = a.Header.Id,
                Key = null,
                Version = a.Header.Version,
                Draft = shared.Draft with { Notes = "Rollback test", Lines = [] }
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => Store(failing).WriteAsync(update, Token));
        }
        var after = Assert.IsType<QuotationData>((await Store(observer).FindAsync(fixture.Buyer.Id, a.Header.Id, Token)).Data);
        Assert.Equal(a.Header.Version, after.Header.Version);
        Assert.Equal(a.Items, after.Items);
        Assert.Equal(a.Notes, after.Notes);
        Assert.False(await observer.AuditLogs.AnyAsync(row => row.ResourceId == a.Header.Id && row.Action == "quotation.update", Token));

        async Task<QuotationResult> RunAsync(QuotationChange command)
        {
            await using var db = fixture.Db();
            return await Store(db).WriteAsync(command, Token);
        }
    }

    [Fact]
    public async Task Sql_RejectsDuplicateNumberAndLineInvalidValuesAndReferencedDeletes()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var quote = Assert.IsType<QuotationData>((await Store(db).WriteAsync(fixture.Command(), Token)).Data);
        var id = quote.Header.Id;
        var item = Assert.Single(quote.Items);
        var duplicate = Guid.NewGuid();
        await ExpectSqlErrorAsync(2601, $"""
            INSERT supplier.Quotations(Id,Number,SupplierId,Status,ValidUntil,Currency,CreatedAt)
            SELECT {duplicate},Number,SupplierId,Status,ValidUntil,Currency,CreatedAt FROM supplier.Quotations WHERE Id={id};
            """);
        await ExpectSqlErrorAsync(2601, $"""
            INSERT supplier.QuotationItems(Id,QuotationId,ProductId,UnitOfMeasureId,Quantity,UnitPrice,CreatedAt)
            SELECT {duplicate},QuotationId,ProductId,UnitOfMeasureId,Quantity,UnitPrice,CreatedAt FROM supplier.QuotationItems WHERE Id={item.Id};
            """);
        await ExpectSqlErrorAsync(547, $"UPDATE supplier.Quotations SET SupplierId={duplicate} WHERE Id={id};");
        await ExpectSqlErrorAsync(547, $"UPDATE supplier.Quotations SET Status=N'draft' WHERE Id={id};");
        await ExpectSqlErrorAsync(547, $"UPDATE supplier.QuotationItems SET Quantity=0 WHERE Id={item.Id};");
        await ExpectSqlErrorAsync(547, $"UPDATE supplier.QuotationItems SET UnitPrice=0 WHERE Id={item.Id};");
        await ExpectSqlErrorAsync(547, $"DELETE FROM supplier.Quotations WHERE Id={id};");
        await ExpectSqlErrorAsync(547, $"DELETE FROM catalog.UnitsOfMeasure WHERE Id={fixture.Unit};");
        Assert.Equal(1, await db.Set<QuotationItem>().CountAsync(line => line.QuotationId == id, Token));

        async Task ExpectSqlErrorAsync(int code, FormattableString sql) =>
            Assert.Equal(code, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(sql, Token))).Number);
    }

    private static QuotationStore Store(OfficeSupplyDbContext db)
    {
        var clock = new FixedClock();
        return new(db, new PermissionReader(db), new SqlDocumentNumberGenerator(db, clock), new IdempotencyStore(db), clock);
    }

    private static Task<long> CounterAsync(OfficeSupplyDbContext db) => db.Database.SqlQueryRaw<long>("""
        SELECT LastNumber AS [Value] FROM [system].[DocumentCounters] WHERE DocumentType=N'QTN' AND Period='204201'
        """).SingleAsync(Token);

    private static async Task<QuotationResponse> ReadAsync(HttpResponseMessage response) =>
        Assert.IsType<QuotationResponse>(await response.Content.ReadFromJsonAsync<QuotationResponse>(Token));

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string uri, object body,
        string? csrf, Guid? key = null, string? version = null)
    {
        using var request = new HttpRequestMessage(method, uri) { Content = JsonContent.Create(body) };
        if (csrf is not null) request.Headers.Add("X-XSRF-TOKEN", csrf);
        if (key is { } value) request.Headers.Add("Idempotency-Key", value.ToString("D"));
        if (version is not null) request.Headers.Add("If-Match", $"\"{version}\"");
        return await client.SendAsync(request, Token);
    }

    private static async Task<string> CsrfAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/auth/csrf", Token);
        var cookie = Assert.Single(SetCookieHeaderValue.ParseList(response.Headers.GetValues("Set-Cookie").ToArray()),
            value => value.Name == "XSRF-TOKEN");
        return Assert.IsType<string>(cookie.Value.Value);
    }

    private static void AssertHeaders(JsonElement operation, params string[] names)
    {
        var headers = operation.GetProperty("parameters").EnumerateArray()
            .Where(row => row.GetProperty("in").GetString() == "header" && row.GetProperty("required").GetBoolean())
            .Select(row => row.GetProperty("name").GetString()).Order().ToArray();
        Assert.Equal(names.Order(), headers);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FailAfterSave(int save) : SaveChangesInterceptor
    {
        internal const string Message = "Quotation fixture failed after writing.";
        private int _writes;

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default) =>
            ++_writes == save ? throw new InvalidOperationException(Message) : ValueTask.FromResult(result);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _connection;
        private readonly string _password = Guid.NewGuid().ToString("N");
        private readonly WebApplicationFactory<Program> _factory;
        internal ApplicationUser Buyer { get; private set; } = new();
        internal ApplicationUser Admin { get; private set; } = new();
        internal Guid BuyerRole { get; private set; }
        internal Guid Supplier { get; private set; }
        internal Guid OtherSupplier { get; private set; }
        internal Guid Product { get; private set; }
        internal Guid Unit { get; private set; }
        internal Guid OtherUnit { get; private set; }

        private Fixture(bool supplierPrices, bool purchaseDrafts)
        {
            var value = Environment.GetEnvironmentVariable(purchaseDrafts ? "QLVPP_SQL_PURCHASE_DRAFT_TEST_CONNECTION_STRING" :
                supplierPrices ? "QLVPP_SQL_SUPPLIER_PRICE_TEST_CONNECTION_STRING" : "QLVPP_SQL_QUOTATION_TEST_CONNECTION_STRING");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(value), "Requires a dedicated Purchasing LocalDB catalog.");
            var target = new SqlConnectionStringBuilder(value);
            Assert.Matches(@"^\(localdb\)\\QLVPP_S45_[a-f0-9]{8}$", target.DataSource);
            Assert.Matches(purchaseDrafts ? "^QLVPP_S56_[a-f0-9]{10}_(Clean|Upgrade)$" :
                supplierPrices ? "^QLVPP_S53_[a-f0-9]{10}_(Clean|Upgrade)$" :
                "^QLVPP_S51_[a-f0-9]{10}_(Clean|Upgrade)$", target.InitialCatalog);
            _connection = target.ConnectionString;
            _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development").ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = _connection,
                        ["EmailConfiguration:EnableDelivery"] = "false"
                    }));
                builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(new FixedClock()));
            });
        }

        internal static async Task<Fixture> CreateAsync(bool supplierPrices = false, bool purchaseDrafts = false)
        {
            var fixture = new Fixture(supplierPrices, purchaseDrafts);
            await fixture.SeedAsync();
            if (supplierPrices)
            {
                await using var db = fixture.Db();
                await db.Database.ExecuteSqlAsync($"""
                    INSERT [identity].[RolePermissions](RoleId,PermissionId,Scope)
                    SELECT {fixture.BuyerRole},Id,N'All' FROM [identity].[Permissions] WHERE [Key]=N'prices.manage'
                    """, Token);
            }
            if (purchaseDrafts)
            {
                await using var db = fixture.Db();
                await db.Database.ExecuteSqlAsync($"""
                    INSERT [identity].[RolePermissions](RoleId,PermissionId,Scope)
                    SELECT {fixture.BuyerRole},Id,N'All' FROM [identity].[Permissions]
                    WHERE [Key] IN (N'purchase-orders.manage',N'purchase-orders.view',N'requisitions.consolidate')
                    """, Token);
            }
            return fixture;
        }

        internal OfficeSupplyDbContext Db(params IInterceptor[] interceptors) => new(
            new DbContextOptionsBuilder<OfficeSupplyDbContext>().UseSqlServer(_connection, sql => sql.UseCompatibilityLevel(130))
                .AddInterceptors(interceptors).Options);

        private async Task SeedAsync()
        {
            var prefix = $"QTN-{Guid.NewGuid():N}"[..20];
            await using var scope = _factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
            var role = new ApplicationRole { Name = prefix, CreatedAt = Now };
            Assert.True((await roles.CreateAsync(role)).Succeeded);
            BuyerRole = role.Id;
            await db.Database.ExecuteSqlAsync($"""
                INSERT [identity].[RolePermissions](RoleId,PermissionId,Scope)
                SELECT {role.Id},Id,N'All' FROM [identity].[Permissions] WHERE [Key] IN (N'quotations.manage', N'prices.view')
                """, Token);
            Buyer = await AddUserAsync("buyer", prefix);
            Admin = await AddUserAsync("admin", "SystemAdmin");
            var supplier = new Supplier(new(prefix, "Quotation supplier", null, null, null), Now, Buyer.Id);
            var other = new Supplier(new(prefix + "-ALT", "Second supplier", null, null, null), Now, Buyer.Id);
            var unit = new UnitOfMeasure(prefix, "Quotation unit", Now, Buyer.Id);
            var alternate = new UnitOfMeasure(prefix + "-ALT", "Second unit", Now, Buyer.Id);
            var category = new Category(prefix, "Quotation category", Now, Buyer.Id);
            var product = new Product(new(prefix, "Quotation product", category.Id, unit.Id, null, 0m), Now, Buyer.Id);
            db.AddRange(supplier, other, unit, alternate, category, product);
            await db.SaveChangesAsync(Token);
            (Supplier, OtherSupplier, Product, Unit, OtherUnit) = (supplier.Id, other.Id, product.Id, unit.Id, alternate.Id);

            async Task<ApplicationUser> AddUserAsync(string suffix, string assignedRole)
            {
                var user = new ApplicationUser
                {
                    UserName = $"{prefix}-{suffix}",
                    Email = $"{prefix}-{suffix}@example.test",
                    CreatedAt = Now,
                    MustChangePassword = false
                };
                Assert.True((await users.CreateAsync(user, _password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(user, assignedRole)).Succeeded);
                return user;
            }
        }

        internal HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        internal async Task<HttpClient> LoginAsync(ApplicationUser user)
        {
            var client = Client();
            using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/auth/login",
                new LoginRequest(Assert.IsType<string>(user.UserName), _password), await CsrfAsync(client));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            return client;
        }

        internal QuotationDraftRequest Body() => new(Supplier, new(2030, 1, 1), null, null,
            [new(Product, "1.125", "999999999999999.9999")]);

        internal QuotationChange Command() => new(Buyer.Id, "quotation-fixture", null, Guid.NewGuid(), null,
            new(Supplier, new(2030, 1, 1), "VND", "Original", [new(Product, Guid.Empty, 1.125m, 5m)]));

        public ValueTask DisposeAsync() => _factory.DisposeAsync();
    }
}
