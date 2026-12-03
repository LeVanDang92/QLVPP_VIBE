using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Suppliers;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class SupplierApiTests
{
    private const string Route = "/api/v1/suppliers";

    [Fact]
    public async Task Suppliers_EnforceAuthorizationAndPersistAuditedIdempotentChanges()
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
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var password = Guid.NewGuid().ToString("N");
        var prefix = "SUP-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var actor = MakeUser("purchasing");
        var viewer = MakeUser("viewer");
        var unrelated = MakeUser("admin");
        var catalogUser = MakeUser("catalog");
        var catalogRole = new ApplicationRole { Name = prefix + "-catalog", CreatedAt = DateTimeOffset.UtcNow };
        var actorIds = new[] { actor.Id, viewer.Id, unrelated.Id, catalogUser.Id };
        using var admin = Client(factory);
        using var otherSession = Client(factory);
        using var reader = Client(factory);
        using var systemAdmin = Client(factory);
        using var catalogOnly = Client(factory);
        var validInput = new SupplierRequest(prefix, "Công ty Văn phòng phẩm", "sales@example.test",
            "024 1234 5678", "Hà Nội, Việt Nam");
        try
        {
            Assert.True((await users.CreateAsync(actor, password)).Succeeded);
            Assert.True((await users.CreateAsync(viewer, password)).Succeeded);
            Assert.True((await users.CreateAsync(unrelated, password)).Succeeded);
            Assert.True((await users.CreateAsync(catalogUser, password)).Succeeded);
            Assert.True((await roles.CreateAsync(catalogRole)).Succeeded);
            Assert.Equal(2, await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [identity].[RolePermissions] ([RoleId],[PermissionId],[Scope])
                SELECT {catalogRole.Id}, [Id], N'All' FROM [identity].[Permissions]
                WHERE [Key] IN (N'catalog.view',N'catalog.manage');
                """, ct));
            Assert.True((await users.AddToRoleAsync(catalogUser, prefix + "-catalog")).Succeeded);
            Assert.True((await users.AddToRoleAsync(actor, "PurchasingStaff")).Succeeded);
            Assert.True((await users.AddToRoleAsync(viewer, "DepartmentStaff")).Succeeded);
            Assert.True((await users.AddToRoleAsync(unrelated, "SystemAdmin")).Succeeded);

            using var anonymous = await admin.GetAsync(Route, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            await LoginAsync(admin, actor, password, ct);
            await LoginAsync(otherSession, actor, password, ct);
            await LoginAsync(reader, viewer, password, ct);
            await LoginAsync(systemAdmin, unrelated, password, ct);
            await LoginAsync(catalogOnly, catalogUser, password, ct);

            using var denied = await systemAdmin.GetAsync(Route, ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            var catalogProfile = await catalogOnly.GetFromJsonAsync<CurrentUserResponse>("/api/v1/auth/me", ct);
            Assert.NotNull(catalogProfile);
            Assert.Contains(catalogProfile.Permissions, permission => permission.Permission == "catalog.manage");
            using var deniedCatalogRead = await catalogOnly.GetAsync(Route, ct);
            Assert.Equal(HttpStatusCode.Forbidden, deniedCatalogRead.StatusCode);
            using var deniedCatalogWrite = await SendAsync(catalogOnly, HttpMethod.Post, Route, validInput, Guid.NewGuid(), null, ct);
            Assert.Equal(HttpStatusCode.Forbidden, deniedCatalogWrite.StatusCode);
            using var missing = await admin.GetAsync($"{Route}/{Guid.NewGuid()}", ct);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            using var deniedMutation = await SendAsync(reader, HttpMethod.Post, Route, new SupplierRequest(prefix, "Denied"),
                Guid.NewGuid(), null, ct);
            Assert.Equal(HttpStatusCode.Forbidden, deniedMutation.StatusCode);
            using var noCsrf = await admin.PostAsJsonAsync(Route, new SupplierRequest(prefix, "No CSRF"), ct);
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
            Assert.Contains("CSRF_INVALID", await noCsrf.Content.ReadAsStringAsync(ct));
            using var invalidCsrf = await SendAsync(admin, HttpMethod.Post, Route, new SupplierRequest(prefix, "Invalid CSRF"),
                Guid.NewGuid(), null, ct, invalidAntiforgery: true);
            Assert.Equal(HttpStatusCode.BadRequest, invalidCsrf.StatusCode);
            Assert.Contains("CSRF_INVALID", await invalidCsrf.Content.ReadAsStringAsync(ct));
            using var invalidEmail = await SendAsync(admin, HttpMethod.Post, Route,
                validInput with { Email = "not-an-email" }, Guid.NewGuid(), null, ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalidEmail.StatusCode);
            Assert.Contains("INVALID_SUPPLIER_EMAIL", await invalidEmail.Content.ReadAsStringAsync(ct));
            foreach (var invalid in new[] { validInput with { Phone = new string('0', 33) },
                validInput with { Address = new string('A', 1001) } })
            {
                using var rejected = await SendAsync(admin, HttpMethod.Post, Route, invalid, Guid.NewGuid(), null, ct);
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            }

            var key = Guid.NewGuid();
            var overpostedId = Guid.NewGuid();
            using var created = await SendAsync(admin, HttpMethod.Post, Route,
                new
                {
                    code = $" {prefix.ToLowerInvariant()} ",
                    name = validInput.Name,
                    email = $" {validInput.Email} ",
                    phone = $" {validInput.Phone} ",
                    address = $" {validInput.Address} ",
                    id = overpostedId,
                    isActive = false,
                    createdBy = unrelated.Id,
                    currentPrice = "1000.000"
                },
                key, null, ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var item = Assert.IsType<SupplierResponse>(await created.Content.ReadFromJsonAsync<SupplierResponse>(ct));
            Assert.Equal(prefix, item.Code);
            Assert.Equal(validInput.Name, item.Name);
            Assert.Equal(validInput.Email, item.Email);
            Assert.Equal(validInput.Phone, item.Phone);
            Assert.Equal(validInput.Address, item.Address);
            using var payload = JsonDocument.Parse(await created.Content.ReadAsStringAsync(ct));
            var exposedNames = payload.RootElement.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "address", "code", "createdAt", "email", "id", "isActive", "name", "phone", "updatedAt", "version" }, exposedNames);
            Assert.True(item.IsActive);
            Assert.NotEqual(overpostedId, item.Id);
            Assert.EndsWith($"{Route}/{item.Id}", created.Headers.Location?.ToString());
            Assert.Equal($"\"{item.Version}\"", created.Headers.ETag?.Tag);
            var firstVersion = created.Headers.ETag?.Tag;

            using var replay = await SendAsync(admin, HttpMethod.Post, Route, validInput, key, null, ct);
            Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
            Assert.Equal(firstVersion, replay.Headers.ETag?.Tag);
            var repeated = await replay.Content.ReadFromJsonAsync<SupplierResponse>(ct);
            Assert.Equal(item.Id, repeated?.Id);
            using var different = await SendAsync(admin, HttpMethod.Post, Route,
                validInput with { Phone = "+84 24 1234 5678" }, key, null, ct);
            Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
            Assert.Contains("IDEMPOTENCY_CONFLICT", await different.Content.ReadAsStringAsync(ct));
            using var duplicate = await SendAsync(admin, HttpMethod.Post, Route,
                new SupplierRequest(prefix.ToLowerInvariant(), "Duplicate"), Guid.NewGuid(), null, ct);
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Contains("DUPLICATE_VALUE", await duplicate.Content.ReadAsStringAsync(ct));

            var racingCode = prefix + "-R";
            var racing = await Task.WhenAll(
                SendAsync(admin, HttpMethod.Post, Route, new SupplierRequest(racingCode, "Race"), Guid.NewGuid(), null, ct),
                SendAsync(otherSession, HttpMethod.Post, Route, new SupplierRequest(racingCode.ToLowerInvariant(), "Race"),
                    Guid.NewGuid(), null, ct));
            foreach (var response in racing)
            {
                response.Dispose();
            }
            Assert.Single(racing, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(racing, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal(1, await db.Suppliers.CountAsync(row => row.Code == racingCode, ct));

            var path = $"{Route}/{item.Id}";
            using var missingVersion = await SendAsync(admin, HttpMethod.Put, path, new SupplierRequest(prefix, "New"), null, null, ct);
            Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
            using var edit = await SendAsync(admin, HttpMethod.Put, path,
                validInput with { Name = "Updated", Email = "   ", Phone = "+84 24 1234 5678", Address = null }, null, firstVersion, ct);
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            var editedVersion = edit.Headers.ETag?.Tag;
            Assert.NotEqual(firstVersion, editedVersion);
            using var stale = await SendAsync(admin, HttpMethod.Put, path, new SupplierRequest(prefix, "Stale"), null, firstVersion, ct);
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
            var inactive = Assert.IsType<SupplierResponse>(await reader.GetFromJsonAsync<SupplierResponse>(path, ct));
            Assert.False(inactive.IsActive);
            Assert.Equal("Updated", inactive.Name);
            Assert.Null(inactive.Email);
            Assert.Equal("+84 24 1234 5678", inactive.Phone);
            Assert.Null(inactive.Address);

            var filtered = Assert.IsType<SupplierPageResponse>(await reader.GetFromJsonAsync<SupplierPageResponse>(
                $"{Route}?search={prefix.ToLowerInvariant()}&isActive=false&sort=-code&pageSize=1", ct));
            Assert.Equal(item.Id, Assert.Single(filtered.Items).Id);
            Assert.Equal(inactive.Version, filtered.Items[0].Version);
            var active = Assert.IsType<SupplierPageResponse>(await reader.GetFromJsonAsync<SupplierPageResponse>(
                $"{Route}?search={prefix}&isActive=true&pageSize=1", ct));
            Assert.Equal(racingCode, Assert.Single(active.Items).Code);
            Assert.Null(active.Items[0].Email);
            Assert.Null(active.Items[0].Phone);
            Assert.Null(active.Items[0].Address);
            var second = Assert.IsType<SupplierPageResponse>(await reader.GetFromJsonAsync<SupplierPageResponse>(
                $"{Route}?search={prefix}&sort=code&page=2&pageSize=1", ct));
            Assert.Equal(2, second.TotalCount);
            Assert.Equal(racingCode, Assert.Single(second.Items).Code);
            using var oversized = await reader.GetAsync($"{Route}?pageSize=101", ct);
            Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
            using var invalidSort = await reader.GetAsync($"{Route}?sort=createdBy", ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalidSort.StatusCode);
            var logs = await db.AuditLogs.AsNoTracking().Where(log => log.ResourceId == item.Id)
                .OrderBy(log => log.OccurredAt).ThenBy(log => log.Id).ToArrayAsync(ct);
            Assert.Equal(new[] { "supplier.create", "supplier.update", "supplier.deactivate" }, logs.Select(log => log.Action));
            Assert.All(logs, log => Assert.Equal(actor.Id, log.ActorId));
            Assert.All(logs, log => Assert.False(string.IsNullOrWhiteSpace(log.CorrelationId)));
            using var beforeEdit = JsonDocument.Parse(Assert.IsType<string>(logs[1].BeforeJson));
            using var afterEdit = JsonDocument.Parse(Assert.IsType<string>(logs[1].AfterJson));
            Assert.Equal(validInput.Email, beforeEdit.RootElement.GetProperty("Email").GetString());
            Assert.Equal(JsonValueKind.Null, afterEdit.RootElement.GetProperty("Email").ValueKind);
            Assert.Equal("+84 24 1234 5678", afterEdit.RootElement.GetProperty("Phone").GetString());
            Assert.Equal(actor.Id, await db.Suppliers.Where(supplier => supplier.Id == item.Id).Select(supplier => supplier.CreatedBy)
                .SingleAsync(ct));

            Assert.True((await users.RemoveFromRoleAsync(actor, "PurchasingStaff")).Succeeded);
            Assert.True((await users.UpdateSecurityStampAsync(actor)).Succeeded);
            await LoginAsync(admin, actor, password, ct);
            using var revokedReplay = await SendAsync(admin, HttpMethod.Post, Route, validInput, key, null, ct);
            Assert.Equal(HttpStatusCode.Forbidden, revokedReplay.StatusCode);
        }
        finally
        {
            // Only test-created IDs and the random supplier prefix belong to this fixture.
            var supplierIds = db.Suppliers.Where(row => row.CreatedBy == actor.Id && row.Code.StartsWith(prefix))
                .Select(row => row.Id);
            await db.AuditLogs.Where(log => (log.ActorId.HasValue && actorIds.Contains(log.ActorId.Value)) ||
                (log.ResourceId.HasValue && supplierIds.Contains(log.ResourceId.Value))).ExecuteDeleteAsync(CancellationToken.None);
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] IN ({actor.Id}, {viewer.Id}, {unrelated.Id}, {catalogUser.Id});
                """, CancellationToken.None);
            await db.Suppliers.Where(row => supplierIds.Contains(row.Id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.UserSessions.Where(session => actorIds.Contains(session.UserId)).ExecuteDeleteAsync(CancellationToken.None);
            await db.Users.Where(user => actorIds.Contains(user.Id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.RolePermissions.Where(grant => grant.RoleId == catalogRole.Id).ExecuteDeleteAsync(CancellationToken.None);
            await db.Roles.Where(role => role.Id == catalogRole.Id).ExecuteDeleteAsync(CancellationToken.None);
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
