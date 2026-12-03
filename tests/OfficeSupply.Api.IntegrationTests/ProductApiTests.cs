using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Catalog;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class ProductApiTests
{
    private const string Route = "/api/v1/products";

    [Fact]
    public async Task Products_EnforceAuthorizationAndPersistAuditedIdempotentChanges()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires VPP_VIBE_TEST_DB.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(connection).InitialCatalog);
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connection })));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var ct = TestContext.Current.CancellationToken;
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = Guid.NewGuid().ToString("N");
        var prefix = "PRD-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var actor = MakeUser("purchasing");
        var viewer = MakeUser("viewer");
        var unrelated = MakeUser("admin");
        var actorIds = new[] { actor.Id, viewer.Id, unrelated.Id };
        var category = new Category(prefix + "-C", "Danh mục thử", DateTimeOffset.UtcNow, actor.Id);
        var racingCategory = new Category(prefix + "-C2", "Danh mục đồng thời", DateTimeOffset.UtcNow, actor.Id);
        var unit = new UnitOfMeasure(prefix + "-U", "Đơn vị thử", DateTimeOffset.UtcNow, actor.Id);
        var alternateCategory = new Category(prefix + "-C3", "Danh mục thay thế", DateTimeOffset.UtcNow, actor.Id);
        var alternateUnit = new UnitOfMeasure(prefix + "-U2", "Đơn vị thay thế", DateTimeOffset.UtcNow, actor.Id);
        using var admin = Client(factory);
        using var otherSession = Client(factory);
        using var reader = Client(factory);
        using var noCatalog = Client(factory);
        try
        {
            Assert.True((await users.CreateAsync(actor, password)).Succeeded);
            Assert.True((await users.CreateAsync(viewer, password)).Succeeded);
            Assert.True((await users.CreateAsync(unrelated, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(actor, "PurchasingStaff")).Succeeded);
            Assert.True((await users.AddToRoleAsync(viewer, "DepartmentStaff")).Succeeded);
            Assert.True((await users.AddToRoleAsync(unrelated, "SystemAdmin")).Succeeded);
            db.AddRange(category, racingCategory, unit, alternateCategory, alternateUnit);
            await db.SaveChangesAsync(ct);

            using var anonymous = await admin.GetAsync(Route, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            await LoginAsync(admin, actor, password, ct);
            await LoginAsync(otherSession, actor, password, ct);
            await LoginAsync(reader, viewer, password, ct);
            await LoginAsync(noCatalog, unrelated, password, ct);

            using var denied = await noCatalog.GetAsync(Route, ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var missing = await admin.GetAsync($"{Route}/{Guid.NewGuid()}", ct);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            using var deniedMutation = await SendAsync(reader, HttpMethod.Post, Route, Request(prefix, "Denied"),
                Guid.NewGuid(), null, ct);
            Assert.Equal(HttpStatusCode.Forbidden, deniedMutation.StatusCode);
            using var noCsrf = await admin.PostAsJsonAsync(Route, Request(prefix, "No CSRF"), ct);
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
            Assert.Contains("CSRF_INVALID", await noCsrf.Content.ReadAsStringAsync(ct));
            using var invalidCsrf = await SendAsync(admin, HttpMethod.Post, Route, Request(prefix, "Invalid CSRF"),
                Guid.NewGuid(), null, ct, invalidAntiforgery: true);
            Assert.Equal(HttpStatusCode.BadRequest, invalidCsrf.StatusCode);
            Assert.Contains("CSRF_INVALID", await invalidCsrf.Content.ReadAsStringAsync(ct));

            var key = Guid.NewGuid();
            var overpostedId = Guid.NewGuid();
            using var created = await SendAsync(admin, HttpMethod.Post, Route,
                new
                {
                    code = $" {prefix.ToLowerInvariant()} ",
                    name = " Giấy A4 ",
                    categoryId = category.Id,
                    unitOfMeasureId = unit.Id,
                    minimumStockLevel = "999999999999999.999",
                    id = overpostedId,
                    isActive = false,
                    createdBy = unrelated.Id
                },
                key, null, ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var item = Assert.IsType<ProductResponse>(await created.Content.ReadFromJsonAsync<ProductResponse>(ct));
            Assert.Equal(prefix, item.Code);
            Assert.Equal("Giấy A4", item.Name);
            Assert.Equal("999999999999999.999", item.MinimumStockLevel);
            Assert.Equal(category.Name, item.CategoryName);
            Assert.Equal(unit.Name, item.UnitOfMeasureName);
            Assert.True(item.IsActive);
            Assert.NotEqual(overpostedId, item.Id);
            Assert.EndsWith($"{Route}/{item.Id}", created.Headers.Location?.ToString());
            Assert.Equal($"\"{item.Version}\"", created.Headers.ETag?.Tag);
            var firstVersion = created.Headers.ETag?.Tag;

            using var replay = await SendAsync(admin, HttpMethod.Post, Route,
                Request(prefix, "Giấy A4") with { MinimumStockLevel = "0999999999999999.999" }, key, null, ct);
            Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
            Assert.Equal(firstVersion, replay.Headers.ETag?.Tag);
            var repeated = await replay.Content.ReadFromJsonAsync<ProductResponse>(ct);
            Assert.Equal(item.Id, repeated?.Id);
            using var different = await SendAsync(admin, HttpMethod.Post, Route, Request(prefix, "Khác"), key, null, ct);
            Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
            Assert.Contains("IDEMPOTENCY_CONFLICT", await different.Content.ReadAsStringAsync(ct));
            using var duplicate = await SendAsync(admin, HttpMethod.Post, Route,
                Request(prefix.ToLowerInvariant(), "Duplicate"), Guid.NewGuid(), null, ct);
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Contains("DUPLICATE_VALUE", await duplicate.Content.ReadAsStringAsync(ct));

            var racingCode = prefix + "-R";
            var racing = await Task.WhenAll(
                SendAsync(admin, HttpMethod.Post, Route, Request(racingCode, "Race"), Guid.NewGuid(), null, ct),
                SendAsync(otherSession, HttpMethod.Post, Route, Request(racingCode.ToLowerInvariant(), "Race"),
                    Guid.NewGuid(), null, ct));
            foreach (var response in racing)
            {
                response.Dispose();
            }
            Assert.Single(racing, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(racing, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(1, await db.Products.CountAsync(row => row.Code == racingCode, ct));

            var path = $"{Route}/{item.Id}";
            using var invalidCategory = await SendAsync(admin, HttpMethod.Post, Route,
                Request(prefix + "-BAD-C", "Unknown category") with { CategoryId = Guid.NewGuid() }, Guid.NewGuid(), null, ct);
            Assert.Contains("INVALID_CATEGORY", await invalidCategory.Content.ReadAsStringAsync(ct));
            using var invalidUnit = await SendAsync(admin, HttpMethod.Post, Route,
                Request(prefix + "-BAD-U", "Unknown unit") with { UnitOfMeasureId = Guid.NewGuid() }, Guid.NewGuid(), null, ct);
            Assert.Contains("INVALID_UNIT_OF_MEASURE", await invalidUnit.Content.ReadAsStringAsync(ct));
            foreach (var invalid in new[] { "-1", "1.0000", "1000000000000000", "NaN", "1,2" })
            {
                using var invalidQuantity = await SendAsync(admin, HttpMethod.Post, Route,
                    Request(prefix + "-BAD-Q", "Invalid quantity") with { MinimumStockLevel = invalid }, Guid.NewGuid(), null, ct);
                Assert.Equal(HttpStatusCode.BadRequest, invalidQuantity.StatusCode);
                Assert.Contains("INVALID_MINIMUM_STOCK_LEVEL", await invalidQuantity.Content.ReadAsStringAsync(ct));
            }

            await AssertForeignKeysAsync(db, prefix, category.Id, unit.Id, ct);
            await AssertConcurrentReferenceChangeAsync(connection, racingCategory.Id, otherSession,
                Request(prefix + "-WAIT", "Concurrent") with { CategoryId = racingCategory.Id }, ct);
            await DeactivateReferenceAsync(admin, "categories", category.Id, ct);
            await DeactivateReferenceAsync(admin, "units", unit.Id, ct);
            var historical = Assert.IsType<ProductResponse>(await reader.GetFromJsonAsync<ProductResponse>(path, ct));
            Assert.False(historical.CategoryIsActive);
            Assert.False(historical.UnitOfMeasureIsActive);
            Assert.True(historical.IsActive);
            Assert.Equal(category.Id, historical.CategoryId);
            Assert.Equal(unit.Id, historical.UnitOfMeasureId);
            using var inactiveCategory = await SendAsync(admin, HttpMethod.Post, Route, Request(prefix + "-NEW", "Inactive"),
                Guid.NewGuid(), null, ct);
            Assert.Contains("INACTIVE_CATEGORY", await inactiveCategory.Content.ReadAsStringAsync(ct));
            using var inactiveUnit = await SendAsync(admin, HttpMethod.Post, Route,
                Request(prefix + "-NEW", "Inactive unit") with { CategoryId = alternateCategory.Id }, Guid.NewGuid(), null, ct);
            Assert.Contains("INACTIVE_UNIT_OF_MEASURE", await inactiveUnit.Content.ReadAsStringAsync(ct));
            using var anotherInactive = await SendAsync(admin, HttpMethod.Put, path,
                Request(prefix, "Another inactive") with { CategoryId = racingCategory.Id }, null, firstVersion, ct);
            Assert.Contains("INACTIVE_CATEGORY", await anotherInactive.Content.ReadAsStringAsync(ct));

            using var missingVersion = await SendAsync(admin, HttpMethod.Put, path, Request(prefix, "New"), null, null, ct);
            Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
            using var edit = await SendAsync(admin, HttpMethod.Put, path,
                Request(prefix, "Updated") with { MinimumStockLevel = "0.125", Description = "  Giấy kiểm thử  " }, null, firstVersion, ct);
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            var editedVersion = edit.Headers.ETag?.Tag;
            Assert.NotEqual(firstVersion, editedVersion);
            using var stale = await SendAsync(admin, HttpMethod.Put, path, Request(prefix, "Stale"), null, firstVersion, ct);
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

            var deactivateKey = Guid.NewGuid();
            using var deactivate = await SendAsync(admin, HttpMethod.Post, $"{path}/deactivate", new { }, deactivateKey, editedVersion, ct);
            Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            using var deactivateReplay = await SendAsync(admin, HttpMethod.Post, $"{path}/deactivate", new { }, deactivateKey, editedVersion, ct);
            Assert.Equal(HttpStatusCode.OK, deactivateReplay.StatusCode);
            var inactiveTag = deactivate.Headers.ETag?.Tag;
            using var repeatDeactivation = await SendAsync(admin, HttpMethod.Post, $"{path}/deactivate", new { },
                Guid.NewGuid(), inactiveTag, ct);
            Assert.Equal(HttpStatusCode.OK, repeatDeactivation.StatusCode);
            Assert.Equal(inactiveTag, repeatDeactivation.Headers.ETag?.Tag);
            var inactive = Assert.IsType<ProductResponse>(await reader.GetFromJsonAsync<ProductResponse>(path, ct));
            Assert.False(inactive.IsActive);
            Assert.Equal("Updated", inactive.Name);
            Assert.Equal("0.125", inactive.MinimumStockLevel);
            Assert.Equal("Giấy kiểm thử", inactive.Description);

            var filtered = Assert.IsType<ProductPageResponse>(await reader.GetFromJsonAsync<ProductPageResponse>(
                $"{Route}?search={prefix.ToLowerInvariant()}&isActive=false&categoryId={category.Id}&unitOfMeasureId={unit.Id}&sort=-code&pageSize=1", ct));
            Assert.Equal(item.Id, Assert.Single(filtered.Items).Id);
            Assert.Equal(inactive.Version, filtered.Items[0].Version);
            var active = Assert.IsType<ProductPageResponse>(await reader.GetFromJsonAsync<ProductPageResponse>(
                $"{Route}?search={prefix}&isActive=true&pageSize=1", ct));
            Assert.Equal(racingCode, Assert.Single(active.Items).Code);
            var second = Assert.IsType<ProductPageResponse>(await reader.GetFromJsonAsync<ProductPageResponse>(
                $"{Route}?search={prefix}&sort=code&page=2&pageSize=1", ct));
            Assert.Equal(2, second.TotalCount);
            Assert.Equal(racingCode, Assert.Single(second.Items).Code);
            using var oversized = await reader.GetAsync($"{Route}?pageSize=101", ct);
            Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
            using var invalidSort = await reader.GetAsync($"{Route}?sort=createdBy", ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalidSort.StatusCode);
            var logs = await db.AuditLogs.AsNoTracking().Where(log => log.ResourceId == item.Id)
                .OrderBy(log => log.OccurredAt).ThenBy(log => log.Id).ToArrayAsync(ct);
            Assert.Equal(new[] { "product.create", "product.update", "product.deactivate" }, logs.Select(log => log.Action));
            Assert.All(logs, log => Assert.Equal(actor.Id, log.ActorId));
            Assert.All(logs, log => Assert.False(string.IsNullOrWhiteSpace(log.CorrelationId)));
            Assert.Equal(actor.Id, await db.Products.Where(unit => unit.Id == item.Id).Select(unit => unit.CreatedBy)
                .SingleAsync(ct));

            var secondItem = Assert.Single(second.Items);
            using var reassigned = await SendAsync(admin, HttpMethod.Put, $"{Route}/{secondItem.Id}", Request(racingCode, "Reassigned") with
            {
                CategoryId = alternateCategory.Id,
                UnitOfMeasureId = alternateUnit.Id,
                MinimumStockLevel = "0"
            }, null, $"\"{secondItem.Version}\"", ct);
            Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
            var assigned = Assert.IsType<ProductResponse>(await reassigned.Content.ReadFromJsonAsync<ProductResponse>(ct));
            Assert.Equal(alternateCategory.Id, assigned.CategoryId);
            Assert.Equal(alternateUnit.Id, assigned.UnitOfMeasureId);
            Assert.Equal("0.000", assigned.MinimumStockLevel);

            Assert.True((await users.RemoveFromRoleAsync(actor, "PurchasingStaff")).Succeeded);
            Assert.True((await users.UpdateSecurityStampAsync(actor)).Succeeded);
            await LoginAsync(admin, actor, password, ct);
            using var revokedReplay = await SendAsync(admin, HttpMethod.Post, Route, Request(prefix, "Giấy A4"), key, null, ct);
            Assert.Equal(HttpStatusCode.Forbidden, revokedReplay.StatusCode);
        }
        finally
        {
            // Only test-created IDs and the random product prefix belong to this fixture.
            var productIds = db.Products.Where(row => row.CreatedBy == actor.Id && row.Code.StartsWith(prefix))
                .Select(row => row.Id);
            await db.AuditLogs.Where(log => (log.ActorId.HasValue && actorIds.Contains(log.ActorId.Value)) ||
                (log.ResourceId.HasValue && productIds.Contains(log.ResourceId.Value))).ExecuteDeleteAsync(CancellationToken.None);
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] IN ({actor.Id}, {viewer.Id}, {unrelated.Id});
                """, CancellationToken.None);
            await db.Products.Where(row => productIds.Contains(row.Id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.Categories.Where(row => row.Id == category.Id || row.Id == racingCategory.Id || row.Id == alternateCategory.Id)
                .ExecuteDeleteAsync(CancellationToken.None);
            await db.UnitsOfMeasure.Where(row => row.Id == unit.Id || row.Id == alternateUnit.Id).ExecuteDeleteAsync(CancellationToken.None);
            await db.UserSessions.Where(session => actorIds.Contains(session.UserId)).ExecuteDeleteAsync(CancellationToken.None);
            await db.Users.Where(user => actorIds.Contains(user.Id)).ExecuteDeleteAsync(CancellationToken.None);
        }

        ApplicationUser MakeUser(string label) => new()
        {
            UserName = $"{prefix}-{label}",
            Email = $"{prefix}-{label}@example.test",
            MustChangePassword = false,
            CreatedAt = DateTimeOffset.UtcNow
        };

        ProductRequest Request(string code, string name) =>
            new(code, name, category.Id, unit.Id, null, "999999999999999.999");
    }

    private static async Task AssertForeignKeysAsync(OfficeSupplyDbContext db, string prefix, Guid categoryId,
        Guid unitId, CancellationToken token)
    {
        foreach (var invalid in new[] { (Guid.NewGuid(), unitId), (categoryId, Guid.NewGuid()) })
        {
            var failure = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"""
                INSERT INTO [catalog].[Products] ([Id],[Code],[Name],[CategoryId],[UnitOfMeasureId],[MinimumStockLevel],[IsActive],[CreatedAt])
                VALUES ({Guid.NewGuid()},{prefix + "-FK"},N'Fixture',{invalid.Item1},{invalid.Item2},0,1,SYSUTCDATETIME());
                """, token));
            Assert.Equal(547, failure.Number);
        }
    }

    private static async Task AssertConcurrentReferenceChangeAsync(string? connection, Guid categoryId, HttpClient client,
        ProductRequest input, CancellationToken token)
    {
        await using var writer = new SqlConnection(connection);
        await writer.OpenAsync(token);
        Assert.Equal("VPP_VIBE_TEST_DB", writer.Database);
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync(token);
        await using var update = writer.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE [catalog].[Categories] SET [IsActive]=0 WHERE [Id]=@category;";
        update.Parameters.AddWithValue("@category", categoryId);
        Assert.Equal(1, await update.ExecuteNonQueryAsync(token));

        var request = SendAsync(client, HttpMethod.Post, Route, input, Guid.NewGuid(), null, token);
        await using var observer = new SqlConnection(connection);
        await observer.OpenAsync(token);
        await using var probe = observer.CreateCommand();
        probe.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id=DB_ID() AND blocking_session_id=@blocker AND wait_type LIKE N'LCK[_]M[_]%';";
        probe.Parameters.AddWithValue("@blocker", writer.ServerProcessId);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var blocked = false;
        while (!request.IsCompleted && !deadline.IsCancellationRequested)
        {
            if (await probe.ExecuteScalarAsync(token) is int count && count > 0)
            {
                blocked = true;
                break;
            }
            await Task.Delay(40, token);
        }

        await transaction.CommitAsync(token);
        using var result = await request;
        Assert.True(blocked);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Contains("INACTIVE_CATEGORY", await result.Content.ReadAsStringAsync(token));
    }

    private static async Task DeactivateReferenceAsync(HttpClient client, string directory, Guid id, CancellationToken token)
    {
        var path = $"/api/v1/{directory}/{id}";
        using var version = await client.GetAsync(path, token);
        Assert.Equal(HttpStatusCode.OK, version.StatusCode);
        using var result = await SendAsync(client, HttpMethod.Post, $"{path}/deactivate", new { },
            Guid.NewGuid(), version.Headers.ETag?.Tag, token);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
    }

    private static HttpClient Client(WebApplicationFactory<Program> host) =>
        host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

    private static async Task LoginAsync(HttpClient client, ApplicationUser user, string password, CancellationToken token)
    {
        using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/auth/login",
            new LoginRequest(user.UserName ?? "", password), null, null, token);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body,
        Guid? key, string? version, CancellationToken token, bool invalidAntiforgery = false)
    {
        using var csrf = await client.GetAsync("/api/v1/auth/csrf", token);
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        var tokenCookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie").Select(value => SetCookieHeaderValue.Parse(value)),
            cookie => cookie.Name == "XSRF-TOKEN");
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-XSRF-TOKEN", invalidAntiforgery ? "invalid-token" : tokenCookie.Value.Value);
        if (key is not null) request.Headers.Add("Idempotency-Key", key.Value.ToString("D"));
        if (version is not null) request.Headers.Add("If-Match", version);
        return await client.SendAsync(request, token);
    }
}
