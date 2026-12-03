using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Inventory;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    private const string ReservationPath = "/api/v1/consolidations/reservations";

    [Fact]
    public async Task Post_RealApi_ValidatesCsrfScopePayloadAndReplay()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var anonymous = NewClient();
        using var admin = NewClient();
        using var buyer = NewClient();
        await LoginAsync(admin, fixture.Admin);
        await LoginAsync(buyer, fixture.Buyer);
        var csrf = await CsrfAsync(buyer);
        var adminCsrf = await CsrfAsync(admin);
        var body = new StockReservationRequest(fixture.First.Id, fixture.Warehouse, "3.125");
        var key = Guid.NewGuid();
        using (var unauthorized = await PostAsync(anonymous, body, key, null)) Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        using (var forbidden = await PostAsync(admin, body, key, adminCsrf)) Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using (var missingCsrf = await PostAsync(buyer, body, key, null)) Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        using (var missingKey = await PostAsync(buyer, body, null, csrf)) Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
        foreach (var input in new[] { "0", "-1", "1.0000", "1e2", "1000000000000000", "1,5" })
        {
            using var invalid = await PostAsync(buyer, body with { Quantity = input }, key, csrf);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        foreach (var invalidBody in new[] { body with { RequisitionItemId = Guid.Empty }, body with { WarehouseId = Guid.Empty } })
        {
            using var invalid = await PostAsync(buyer, invalidBody, key, csrf);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        foreach (var tampered in new[] { body with { RequisitionItemId = Guid.NewGuid() }, body with { WarehouseId = Guid.NewGuid() } })
        {
            using var missing = await PostAsync(buyer, tampered, key, csrf);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
        foreach (var warehouse in new[] { fixture.DepartmentWarehouse, fixture.InactiveCentral })
        {
            using var ineligible = await PostAsync(buyer, body with { WarehouseId = warehouse }, key, csrf);
            Assert.Equal(HttpStatusCode.Conflict, ineligible.StatusCode);
        }

        using var created = await PostAsync(buyer, body, key, csrf);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var result = Assert.IsType<StockReservationResponse>(await created.Content.ReadFromJsonAsync<StockReservationResponse>(Token));
        Assert.Equal((body.RequisitionItemId, body.WarehouseId, "3.125", "3.125"),
            (result.RequisitionItemId, result.WarehouseId, result.Quantity, result.ActiveHeld));
        Assert.NotEqual(Guid.Empty, result.Id);
        Assert.Equal($"\"{result.Version}\"", created.Headers.ETag?.Tag);
        Assert.Null(created.Headers.Location);
        using var replay = await PostAsync(buyer, body, key, csrf);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(result, await replay.Content.ReadFromJsonAsync<StockReservationResponse>(Token));
        using var reuse = await PostAsync(buyer, body with { Quantity = "3.124" }, key, csrf);
        Assert.Equal(HttpStatusCode.Conflict, reuse.StatusCode);
        using (var error = JsonDocument.Parse(await reuse.Content.ReadAsStringAsync(Token)))
            Assert.Equal("IDEMPOTENCY_CONFLICT", error.RootElement.GetProperty("code").GetString());

        using (var spec = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token)))
        {
            var operation = Assert.Single(spec.RootElement.GetProperty("paths").GetProperty(ReservationPath).EnumerateObject());
            Assert.Equal("post", operation.Name);
            var headers = operation.Value.GetProperty("parameters").EnumerateArray().ToArray();
            foreach (var name in new[] { "Idempotency-Key", "X-XSRF-TOKEN" })
                Assert.True(Assert.Single(headers, header => header.GetProperty("name").GetString() == name)
                    .GetProperty("required").GetBoolean());
            Assert.DoesNotContain(headers, header => header.GetProperty("name").GetString() == "If-Match");
        }
        await using var db = fixture.Db();
        await db.Database.ExecuteSqlAsync($"DELETE FROM [identity].[UserRoles] WHERE UserId={fixture.Buyer.Id}", Token);
        using var revoked = await PostAsync(buyer, body, key, csrf);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        await fixture.CheckAsync(fixture.First, 10m, 3.125m, 1);
        return;

        HttpClient NewClient() => fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        async Task LoginAsync(HttpClient client, ApplicationUser user)
        {
            var token = await CsrfAsync(client);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest(Assert.IsType<string>(user.UserName), fixture.Password))
            };
            request.Headers.Add("X-XSRF-TOKEN", token);
            using var response = await client.SendAsync(request, Token);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, StockReservationRequest body, Guid? key, string? csrf)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ReservationPath) { Content = JsonContent.Create(body) };
        if (key is { } value) request.Headers.Add("Idempotency-Key", value.ToString("D"));
        if (csrf is not null) request.Headers.Add("X-XSRF-TOKEN", csrf);
        return await client.SendAsync(request, Token);
    }

    private static async Task<string> CsrfAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/auth/csrf", Token);
        var cookie = Assert.Single(SetCookieHeaderValue.ParseList(response.Headers.GetValues("Set-Cookie").ToArray()),
            value => value.Name == "XSRF-TOKEN");
        return Assert.IsType<string>(cookie.Value.Value);
    }
}
