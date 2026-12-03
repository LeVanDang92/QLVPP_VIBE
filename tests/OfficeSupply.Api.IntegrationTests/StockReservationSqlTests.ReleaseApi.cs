using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Inventory;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    [Fact]
    public async Task Release_RealApi_RequiresPermissionCsrfVersionAndStrictBody()
    {
        await using var fixture = await Fixture.CreateAsync();
        var created = await SeedReleaseAsync(fixture);
        var path = $"{ReservationPath}/{created.Id:D}/release";
        var version = $"\"{created.Version}\"";
        var key = Guid.NewGuid();
        using var buyer = Client();
        using var admin = Client();
        using var anonymous = Client();
        var buyerCsrf = await LoginForReleaseAsync(buyer, fixture.Buyer);
        var adminCsrf = await LoginForReleaseAsync(admin, fixture.Admin);
        var body = new StockReservationReleaseRequest("  Free excess supplies  ");
        using (var denied = await SendAsync(anonymous, body, version, key, null)) Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using (var denied = await SendAsync(admin, body, version, key, adminCsrf)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var missingCsrf = await SendAsync(buyer, body, version, key, null)) Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        using (var missingKey = await SendAsync(buyer, body, version, null, buyerCsrf)) Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
        using (var noMatch = await SendAsync(buyer, body, null, key, buyerCsrf)) Assert.Equal((HttpStatusCode)428, noMatch.StatusCode);
        using (var weakMatch = await SendAsync(buyer, body, "W/" + version, key, buyerCsrf)) Assert.Equal(HttpStatusCode.BadRequest, weakMatch.StatusCode);
        using (var wrongId = await SendAsync(buyer, body, version, key, buyerCsrf, $"{ReservationPath}/{Guid.NewGuid():D}/release"))
            Assert.Equal(HttpStatusCode.NotFound, wrongId.StatusCode);
        foreach (var invalid in new object[] { new { }, new { reason = " " }, new { reason = new string('x', 1001) }, new { reason = "Test", quantity = "1.000" } })
        {
            using var response = await SendAsync(buyer, invalid, version, key, buyerCsrf);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var success = await SendAsync(buyer, body, version, key, buyerCsrf);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        var released = Assert.IsType<StockReservationReleaseResponse>(await success.Content.ReadFromJsonAsync<StockReservationReleaseResponse>(Token));
        Assert.Equal((created.Id, "3.125", "0.000", "3.125", "0.000"),
            (released.Id, released.Quantity, released.ConsumedQuantity, released.ReleasedQuantity, released.ActiveHeld));
        Assert.NotEqual(created.Version, released.Version);
        Assert.Equal($"\"{released.Version}\"", success.Headers.ETag?.Tag);
        using var replay = await SendAsync(buyer, body with { Reason = "Free excess supplies" }, version, key, buyerCsrf);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(released, await replay.Content.ReadFromJsonAsync<StockReservationReleaseResponse>(Token));
        using var conflict = await SendAsync(buyer, body with { Reason = "A different intent" }, version, key, buyerCsrf);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var differentVersion = await SendAsync(buyer, body, $"\"{released.Version}\"", key, buyerCsrf);
        Assert.Equal(HttpStatusCode.Conflict, differentVersion.StatusCode);
        using var stale = await SendAsync(buyer, body, version, Guid.NewGuid(), buyerCsrf);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var exhausted = await SendAsync(buyer, body, $"\"{released.Version}\"", Guid.NewGuid(), buyerCsrf);
        Assert.Equal(HttpStatusCode.Conflict, exhausted.StatusCode);

        using (var spec = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token)))
        {
            var operation = Assert.Single(spec.RootElement.GetProperty("paths").GetProperty(ReservationPath + "/{id}/release").EnumerateObject());
            Assert.Equal("post", operation.Name);
            var parameters = operation.Value.GetProperty("parameters").EnumerateArray().ToArray();
            foreach (var name in new[] { "If-Match", "Idempotency-Key", "X-XSRF-TOKEN" })
                Assert.True(Assert.Single(parameters, parameter => parameter.GetProperty("name").GetString() == name)
                    .GetProperty("required").GetBoolean());
        }

        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"DELETE FROM [identity].[UserRoles] WHERE UserId={fixture.Buyer.Id}", Token);
        using var revoked = await SendAsync(buyer, body, version, key, buyerCsrf);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        Assert.Equal(1, await db.AuditLogs.CountAsync(row => row.Action == ReleaseAction && row.ActorId == fixture.Buyer.Id &&
            row.Reason == "Free excess supplies", Token));
        await fixture.CheckAsync(fixture.First, 10m, 0m, 1);
        return;

        HttpClient Client() => fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        async Task<string> LoginForReleaseAsync(HttpClient client, ApplicationUser user)
        {
            var csrf = await CsrfAsync(client);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest(Assert.IsType<string>(user.UserName), fixture.Password))
            };
            request.Headers.Add("X-XSRF-TOKEN", csrf);
            using var response = await client.SendAsync(request, Token);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            return await CsrfAsync(client);
        }

        async Task<HttpResponseMessage> SendAsync(HttpClient client, object payload, string? match, Guid? requestKey,
            string? csrf, string? route = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, route ?? path) { Content = JsonContent.Create(payload) };
            if (csrf is not null) request.Headers.Add("X-XSRF-TOKEN", csrf);
            if (requestKey is { } value) request.Headers.Add("Idempotency-Key", value.ToString("D"));
            if (match is not null) request.Headers.Add("If-Match", match);
            return await client.SendAsync(request, Token);
        }
    }
}
