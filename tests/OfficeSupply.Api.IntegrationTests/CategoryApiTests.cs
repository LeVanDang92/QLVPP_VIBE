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
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class CategoryApiTests
{
    private const string Route = "/api/v1/categories";

    [Fact]
    public async Task Categories_EnforceAuthorizationAndPersistAuditedIdempotentChanges()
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
        var prefix = "CAT-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var actor = MakeUser("purchasing");
        var viewer = MakeUser("viewer");
        var unrelated = MakeUser("admin");
        var actorIds = new[] { actor.Id, viewer.Id, unrelated.Id };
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
            using var deniedMutation = await SendAsync(reader, HttpMethod.Post, Route, new CategoryRequest(prefix, "Denied"),
                Guid.NewGuid(), null, ct);
            Assert.Equal(HttpStatusCode.Forbidden, deniedMutation.StatusCode);
            using var noCsrf = await admin.PostAsJsonAsync(Route, new CategoryRequest(prefix, "No CSRF"), ct);
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
            Assert.Contains("CSRF_INVALID", await noCsrf.Content.ReadAsStringAsync(ct));

            var key = Guid.NewGuid();
            var overpostedId = Guid.NewGuid();
            using var created = await SendAsync(admin, HttpMethod.Post, Route,
                new { code = $" {prefix.ToLowerInvariant()} ", name = " Giấy ", id = overpostedId, isActive = false, createdBy = unrelated.Id },
                key, null, ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var item = Assert.IsType<CategoryResponse>(await created.Content.ReadFromJsonAsync<CategoryResponse>(ct));
            Assert.Equal(prefix, item.Code);
            Assert.Equal("Giấy", item.Name);
            Assert.True(item.IsActive);
            Assert.NotEqual(overpostedId, item.Id);
            Assert.EndsWith($"{Route}/{item.Id}", created.Headers.Location?.ToString());
            Assert.Equal($"\"{item.Version}\"", created.Headers.ETag?.Tag);
            var firstVersion = created.Headers.ETag?.Tag;

            using var replay = await SendAsync(admin, HttpMethod.Post, Route, new CategoryRequest(prefix, "Giấy"), key, null, ct);
            Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
            Assert.Equal(firstVersion, replay.Headers.ETag?.Tag);
            var repeated = await replay.Content.ReadFromJsonAsync<CategoryResponse>(ct);
            Assert.Equal(item.Id, repeated?.Id);
            using var different = await SendAsync(admin, HttpMethod.Post, Route, new CategoryRequest(prefix, "Khác"), key, null, ct);
            Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
            Assert.Contains("IDEMPOTENCY_CONFLICT", await different.Content.ReadAsStringAsync(ct));
            using var duplicate = await SendAsync(admin, HttpMethod.Post, Route,
                new CategoryRequest(prefix.ToLowerInvariant(), "Duplicate"), Guid.NewGuid(), null, ct);
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Contains("DUPLICATE_VALUE", await duplicate.Content.ReadAsStringAsync(ct));

            var racingCode = prefix + "-R";
            var racing = await Task.WhenAll(
                SendAsync(admin, HttpMethod.Post, Route, new CategoryRequest(racingCode, "Race"), Guid.NewGuid(), null, ct),
                SendAsync(otherSession, HttpMethod.Post, Route, new CategoryRequest(racingCode.ToLowerInvariant(), "Race"),
                    Guid.NewGuid(), null, ct));
            foreach (var response in racing)
            {
                response.Dispose();
            }
            Assert.Single(racing, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(racing, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(1, await db.Categories.CountAsync(row => row.Code == racingCode, ct));

            var path = $"{Route}/{item.Id}";
            using var missingVersion = await SendAsync(admin, HttpMethod.Put, path, new CategoryRequest(prefix, "New"), null, null, ct);
            Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
            using var edit = await SendAsync(admin, HttpMethod.Put, path, new CategoryRequest(prefix, "Updated"), null, firstVersion, ct);
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            var editedVersion = edit.Headers.ETag?.Tag;
            Assert.NotEqual(firstVersion, editedVersion);
            using var stale = await SendAsync(admin, HttpMethod.Put, path, new CategoryRequest(prefix, "Stale"), null, firstVersion, ct);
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
            var inactive = Assert.IsType<CategoryResponse>(await reader.GetFromJsonAsync<CategoryResponse>(path, ct));
            Assert.False(inactive.IsActive);
            Assert.Equal("Updated", inactive.Name);

            var filtered = Assert.IsType<CategoryPageResponse>(await reader.GetFromJsonAsync<CategoryPageResponse>(
                $"{Route}?search={prefix.ToLowerInvariant()}&isActive=false&sort=-code&pageSize=1", ct));
            Assert.Equal(item.Id, Assert.Single(filtered.Items).Id);
            Assert.Equal(inactive.Version, filtered.Items[0].Version);
            using var oversized = await reader.GetAsync($"{Route}?pageSize=101", ct);
            Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
            using var invalidSort = await reader.GetAsync($"{Route}?sort=createdBy", ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalidSort.StatusCode);
            var logs = await db.AuditLogs.AsNoTracking().Where(log => log.ResourceId == item.Id)
                .OrderBy(log => log.OccurredAt).ThenBy(log => log.Id).ToArrayAsync(ct);
            Assert.Equal(new[] { "category.create", "category.update", "category.deactivate" }, logs.Select(log => log.Action));
            Assert.All(logs, log => Assert.Equal(actor.Id, log.ActorId));
            Assert.All(logs, log => Assert.False(string.IsNullOrWhiteSpace(log.CorrelationId)));
            Assert.Equal(actor.Id, await db.Categories.Where(category => category.Id == item.Id).Select(category => category.CreatedBy)
                .SingleAsync(ct));

            Assert.True((await users.RemoveFromRoleAsync(actor, "PurchasingStaff")).Succeeded);
            Assert.True((await users.UpdateSecurityStampAsync(actor)).Succeeded);
            await LoginAsync(admin, actor, password, ct);
            using var revokedReplay = await SendAsync(admin, HttpMethod.Post, Route, new CategoryRequest(prefix, "Giấy"), key, null, ct);
            Assert.Equal(HttpStatusCode.Forbidden, revokedReplay.StatusCode);
        }
        finally
        {
            // Only test-created IDs and the random category prefix belong to this fixture.
            var categoryIds = db.Categories.Where(row => row.CreatedBy == actor.Id && row.Code.StartsWith(prefix))
                .Select(row => row.Id);
            await db.AuditLogs.Where(log => (log.ActorId.HasValue && actorIds.Contains(log.ActorId.Value)) ||
                (log.ResourceId.HasValue && categoryIds.Contains(log.ResourceId.Value))).ExecuteDeleteAsync(CancellationToken.None);
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] IN ({actor.Id}, {viewer.Id}, {unrelated.Id});
                """, CancellationToken.None);
            await db.Categories.Where(row => categoryIds.Contains(row.Id)).ExecuteDeleteAsync(CancellationToken.None);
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
        Guid? key, string? version, CancellationToken token)
    {
        using var csrf = await client.GetAsync("/api/v1/auth/csrf", token);
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        var tokenCookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie").Select(value => SetCookieHeaderValue.Parse(value)),
            cookie => cookie.Name == "XSRF-TOKEN");
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-XSRF-TOKEN", tokenCookie.Value.Value);
        if (key is not null) request.Headers.Add("Idempotency-Key", key.Value.ToString("D"));
        if (version is not null) request.Headers.Add("If-Match", version);
        return await client.SendAsync(request, token);
    }
}
