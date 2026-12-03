using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    [Fact]
    public async Task WorkspaceReads_UseScopedOptionsAndReturnPersistedReleasedHistoryWithCurrentVersion()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var created = await SeedReleaseAsync(fixture);
        var release = await Reserve(db).ReleaseAsync(ReleaseCommand(fixture, created), Token);
        Assert.NotNull(release.Data);
        Assert.Equal(200, release.Status);
        var history = $"/api/v1/consolidations/requisition-items/{fixture.First.Id:D}/reservations";
        const string options = "/api/v1/consolidations/shortages/options";
        using var buyer = Client();
        using var admin = Client();
        using var anonymous = Client();
        await LoginAsync(buyer, fixture.Buyer);
        await LoginAsync(admin, fixture.Admin);
        await ExpectAsync(anonymous, history, HttpStatusCode.Unauthorized);
        await ExpectAsync(admin, history, HttpStatusCode.Forbidden);
        await ExpectAsync(admin, options + "?kind=department", HttpStatusCode.Forbidden);
        await ExpectAsync(buyer, options + "?kind=warehouse", HttpStatusCode.BadRequest);
        await ExpectAsync(buyer, history + "?pageSize=101", HttpStatusCode.BadRequest);
        await ExpectAsync(buyer, $"/api/v1/consolidations/requisition-items/{Guid.NewGuid():D}/reservations", HttpStatusCode.NotFound);

        var result = Assert.IsType<ConsolidationPageResponse<ReservationHistoryLineResponse>>(
            await buyer.GetFromJsonAsync<ConsolidationPageResponse<ReservationHistoryLineResponse>>(history + "?pageSize=1", Token));
        var row = Assert.Single(result.Items);
        Assert.Equal(1, result.TotalCount);
        Assert.Equal((created.Id, fixture.First.Id, fixture.Warehouse, "3.125", "0.000", "3.125", "0.000", release.Data.Version),
            (row.Id, row.RequisitionItemId, row.Warehouse.Id, row.Quantity, row.ConsumedQuantity, row.ReleasedQuantity, row.ActiveHeld, row.Version));
        var more = await buyer.GetFromJsonAsync<ConsolidationPageResponse<ReservationHistoryLineResponse>>(history + "?page=2&pageSize=1", Token);
        Assert.Empty(Assert.IsType<ConsolidationPageResponse<ReservationHistoryLineResponse>>(more).Items);
        var departments = Assert.IsType<ConsolidationPageResponse<ShortageReferenceResponse>>(
            await buyer.GetFromJsonAsync<ConsolidationPageResponse<ShortageReferenceResponse>>(options + "?kind=department&pageSize=1", Token));
        Assert.Equal(3, departments.TotalCount);
        var chosen = Assert.Single(departments.Items);
        var searched = await buyer.GetFromJsonAsync<ConsolidationPageResponse<ShortageReferenceResponse>>(
            options + "?kind=department&search=" + Uri.EscapeDataString(chosen.Code), Token);
        Assert.Equal(chosen, Assert.Single(Assert.IsType<ConsolidationPageResponse<ShortageReferenceResponse>>(searched).Items));

        using var spec = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token));
        var paths = spec.RootElement.GetProperty("paths");
        Assert.Equal("get", Assert.Single(paths.GetProperty(options).EnumerateObject()).Name);
        Assert.Equal("get", Assert.Single(paths.GetProperty("/api/v1/consolidations/requisition-items/{id}/reservations").EnumerateObject()).Name);
        await db.Database.ExecuteSqlAsync($"DELETE FROM [identity].[UserRoles] WHERE UserId={fixture.Buyer.Id}", Token);
        await ExpectAsync(buyer, history, HttpStatusCode.Forbidden);
        await ExpectAsync(buyer, options + "?kind=department", HttpStatusCode.Forbidden);
        return;

        HttpClient Client() => fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        async Task LoginAsync(HttpClient client, ApplicationUser account)
        {
            var csrf = await CsrfAsync(client);
            using var login = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest(Assert.IsType<string>(account.UserName), fixture.Password))
            };
            login.Headers.Add("X-XSRF-TOKEN", csrf);
            using var response = await client.SendAsync(login, Token);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        async Task ExpectAsync(HttpClient client, string path, HttpStatusCode status)
        {
            using var response = await client.GetAsync(path, Token);
            Assert.Equal(status, response.StatusCode);
        }
    }
}
