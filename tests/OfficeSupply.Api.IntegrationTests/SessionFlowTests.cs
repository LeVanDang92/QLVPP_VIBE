using System.Data;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Net.Http.Headers;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class SessionFlowTests
{
    [Fact]
    public async Task AdminSession_ChangesInitialPasswordAndRejectsRevokedCookies()
    {
        var testConnection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(testConnection), "Requires the dedicated SQL test database.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(testConnection).InitialCatalog);
        using var dataFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = testConnection })));
        await using var scope = dataFactory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var ct = TestContext.Current.CancellationToken;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var provisioner = scope.ServiceProvider.GetRequiredService<InitialAdministratorProvisioner>();
        var name = $"agent-test-{Guid.NewGuid():N}";
        var password = Guid.NewGuid().ToString("N");
        var replacement = Guid.NewGuid().ToString("N");
        Assert.True((await provisioner.CreateAsync(name, $"{name}@example.test", password, ct)).Succeeded);
        db.ChangeTracker.Clear();

        using var factory = dataFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<OfficeSupplyDbContext>();
            services.AddSingleton(db);
        }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using var anonymous = await client.GetAsync("/api/v1/auth/me", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var missingToken = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(name, password), ct);
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        using var csrf = await client.GetAsync("/api/v1/auth/csrf", ct);
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);

        using var login = await PostAsync(client, "login", new LoginRequest(name, password), Cookie(csrf, "XSRF-TOKEN"), ct);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var firstSession = Cookie(login, "__Host-qlvpp-session");
        Assert.True(firstSession.Secure);
        Assert.True(firstSession.HttpOnly);
        Assert.Equal("/", firstSession.Path.Value);
        Assert.False(firstSession.Domain.HasValue);
        Assert.Equal(SameSiteMode.Lax, firstSession.SameSite);
        Assert.Null(firstSession.Expires);
        var profile = await client.GetFromJsonAsync<CurrentUserResponse>("/api/v1/auth/me", ct);
        Assert.NotNull(profile);
        Assert.True(profile.MustChangePassword);
        Assert.Contains("SystemAdmin", profile.Roles);
        Assert.Contains(new PermissionGrantResponse("identity.manage", "All"), profile.Permissions);

        using var changed = await PostAsync(client, "change-password", new ChangePasswordRequest(password, replacement),
            Cookie(login, "XSRF-TOKEN"), ct);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        await AssertRejectedAsync(factory, firstSession, ct);

        using var relogin = await PostAsync(client, "login", new LoginRequest(name, replacement), Cookie(changed, "XSRF-TOKEN"), ct);
        Assert.Equal(HttpStatusCode.NoContent, relogin.StatusCode);
        var updated = await client.GetFromJsonAsync<CurrentUserResponse>("/api/v1/auth/me", ct);
        Assert.NotNull(updated);
        Assert.False(updated.MustChangePassword);
        using var missingLogoutToken = await client.PostAsJsonAsync("/api/v1/auth/logout", new { }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, missingLogoutToken.StatusCode);
        using var stillSignedIn = await client.GetAsync("/api/v1/auth/me", ct);
        Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode);
        using var logout = await PostAsync(client, "logout", new { }, Cookie(relogin, "XSRF-TOKEN"), ct);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        await AssertRejectedAsync(factory, Cookie(relogin, "__Host-qlvpp-session"), ct);
        await AssertSessionLimitsAsync(db, profile.UserId, ct);

        var signedOutToken = Cookie(logout, "XSRF-TOKEN");
        var failuresBefore = await db.AuditLogs.CountAsync(log => log.Action == "auth.login.failed", ct);
        using var unknownAccount = await PostAsync(client, "login", new LoginRequest($"unknown-{name}", replacement), signedOutToken, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownAccount.StatusCode);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var rejected = await PostAsync(client, "login", new LoginRequest(name, "invalid-credential"), signedOutToken, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }

        using var lockedOut = await PostAsync(client, "login", new LoginRequest(name, replacement), signedOutToken, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, lockedOut.StatusCode);
        var account = await db.Users.SingleAsync(user => user.Id == profile.UserId, ct);
        Assert.True(account.LockoutEnd > DateTimeOffset.UtcNow);
        account.LockoutEnd = null;
        account.IsActive = false;
        await db.SaveChangesAsync(ct);
        using var throttled = await PostAsync(client, "login", new LoginRequest(name, replacement), signedOutToken, ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        using var inactiveFactory = factory.WithWebHostBuilder(_ => { });
        using var inactiveClient = inactiveFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        using var inactiveCsrf = await inactiveClient.GetAsync("/api/v1/auth/csrf", ct);
        using var inactive = await PostAsync(inactiveClient, "login", new LoginRequest(name, replacement),
            Cookie(inactiveCsrf, "XSRF-TOKEN"), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, inactive.StatusCode);
        Assert.Equal(failuresBefore + 8, await db.AuditLogs.CountAsync(
            log => log.Action == "auth.login.failed" && log.ActorId == null, ct));
        await transaction.RollbackAsync(ct);
    }

    private static SetCookieHeaderValue Cookie(HttpResponseMessage response, string name)
    {
        return Assert.Single(response.Headers.GetValues("Set-Cookie")
            .Select(value => SetCookieHeaderValue.Parse(value)), cookie => cookie.Name == name);
    }

    private static async Task<HttpResponseMessage> PostAsync<T>(
        HttpClient client, string action, T payload, SetCookieHeaderValue token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth/{action}")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("X-XSRF-TOKEN", token.Value.Value);
        return await client.SendAsync(request, ct);
    }

    private static async Task AssertRejectedAsync(
        WebApplicationFactory<Program> factory, SetCookieHeaderValue cookie, CancellationToken ct)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.Add("Cookie", $"{cookie.Name}={cookie.Value}");
        using var response = await client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task AssertSessionLimitsAsync(OfficeSupplyDbContext db, Guid userId, CancellationToken ct)
    {
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId, ct);
        var clock = new ManualTimeProvider();
        var store = new UserSessionStore(db, clock);
        var idle = await store.CreateAsync(user, ct);
        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.False(await store.ValidateAndTouchAsync(userId, idle, ct));

        var active = await store.CreateAsync(user, ct);
        for (var interval = 0; interval < 16; interval++)
        {
            clock.Advance(TimeSpan.FromMinutes(29));
            Assert.True(await store.ValidateAndTouchAsync(userId, active, ct));
        }

        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.False(await store.ValidateAndTouchAsync(userId, active, ct));

        var permissionSession = await store.CreateAsync(user, ct);
        user.PermissionVersion++;
        await db.SaveChangesAsync(ct);
        Assert.False(await store.ValidateAndTouchAsync(userId, permissionSession, ct));
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset current = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => current;

        public void Advance(TimeSpan offset) => current = current.Add(offset);
    }
}
