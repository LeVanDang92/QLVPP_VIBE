using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class StockReservationSqlTests
{
    private const string ShortagePath = "/api/v1/consolidations/shortages";

    [Fact]
    public async Task Shortage_ActualApi_EnforcesCurrentScopeAndExposesOnlyApprovedQuantityFields()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        await SeedReleaseAsync(fixture, 3.125m);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE [catalog].[Products] SET IsActive=0, UnitOfMeasureId={fixture.OtherUnit} WHERE Id={fixture.First.ProductId};
            UPDATE [catalog].[UnitsOfMeasure] SET IsActive=0 WHERE Id={fixture.Unit};
            UPDATE [organization].[Departments] SET IsActive=0 WHERE Id={fixture.Requisitions[0].DepartmentId};
            UPDATE [procurement].[Requisitions] SET Status=N'Fulfilled' WHERE Id={fixture.Requisitions[1].Id};
            INSERT INTO [identity].[UserWarehouseAssignments](UserId,WarehouseId) VALUES ({fixture.Admin.Id},{fixture.Warehouse});
            """, Token);
        using var anonymous = Client();
        using var admin = Client();
        using var owner = Client();
        using var buyer = Client();
        await LoginAsync(admin, fixture.Admin);
        await LoginAsync(owner, fixture.Owner);
        await LoginAsync(buyer, fixture.Buyer);
        var filter = $"?cycleId={fixture.Requisitions[0].CycleId:D}";
        using (var denied = await anonymous.GetAsync(ShortagePath + filter, Token)) Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using (var denied = await admin.GetAsync(ShortagePath + filter, Token)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var denied = await owner.GetAsync(ShortagePath + filter, Token)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var roleName = $"S47-{Guid.NewGuid():N}";
        var temporaryRole = new ApplicationRole { Name = roleName, NormalizedName = roleName.ToUpperInvariant(), CreatedAt = Now };
        var permission = await db.Permissions.Where(row => row.Key == RequisitionPermissions.Consolidate).Select(row => row.Id).SingleAsync(Token);
        db.AddRange(temporaryRole, new RolePermission(temporaryRole.Id, permission, PermissionScope.Department),
            new IdentityUserRole<Guid> { RoleId = temporaryRole.Id, UserId = fixture.Owner.Id });
        await db.SaveChangesAsync(Token);
        try
        {
            using var limited = await owner.GetAsync(ShortagePath + filter + $"&departmentId={fixture.Requisitions[0].DepartmentId:D}", Token);
            Assert.Equal(HttpStatusCode.Forbidden, limited.StatusCode);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM [identity].[RolePermissions] WHERE RoleId={temporaryRole.Id};
                DELETE FROM [identity].[UserRoles] WHERE RoleId={temporaryRole.Id};
                DELETE FROM [identity].[Roles] WHERE Id={temporaryRole.Id};
                """, CancellationToken.None);
        }
        foreach (var invalid in new[] { "&sort=unknown", "&shortageStatus=unknown", "&pageSize=101", "&departmentId=not-a-guid", $"&productId={Guid.Empty:D}" })
        {
            using var bad = await buyer.GetAsync(ShortagePath + filter + invalid, Token);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }
        var before = await SnapshotAsync();
        var path = ShortagePath + filter + $"&requisitionId={fixture.First.RequisitionId:D}&productId={fixture.First.ProductId:D}";
        using var response = await buyer.GetAsync(path, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var page = Assert.IsType<ShortagePageResponse>(await response.Content.ReadFromJsonAsync<ShortagePageResponse>(Token));
        Assert.Equal(1, page.TotalCount);
        var line = Assert.Single(page.Items);
        Assert.Equal((fixture.First.Id, fixture.Unit, "10.000", "0.000", "3.125", "0.000", "6.875"),
            (line.RequisitionItemId, line.UnitOfMeasure.Id, line.Requested, line.Fulfilled, line.Reserved, line.OpenPurchase, line.Shortage));
        Assert.Equal(["DEPARTMENT_INACTIVE", "PRODUCT_INACTIVE", "UNIT_INACTIVE", "BASE_UNIT_CHANGED"], line.ReservationEligibilityIssues);
        foreach (var requestId in new[] { fixture.Requisitions[1].Id, Guid.NewGuid() })
        {
            var filtered = await buyer.GetFromJsonAsync<ShortagePageResponse>(ShortagePath + filter + $"&requisitionId={requestId:D}", Token);
            Assert.Equal(0, filtered?.TotalCount);
            Assert.Empty(Assert.IsType<ShortagePageResponse>(filtered).Items);
        }
        var repeat = await buyer.GetFromJsonAsync<ShortagePageResponse>(path, Token);
        Assert.Equal(line.Shortage, Assert.Single(Assert.IsType<ShortagePageResponse>(repeat).Items).Shortage);
        Assert.Equal(before, await SnapshotAsync());

        using (var spec = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token)))
        {
            Assert.Equal("get", Assert.Single(spec.RootElement.GetProperty("paths").GetProperty(ShortagePath).EnumerateObject()).Name);
            var schemas = spec.RootElement.GetProperty("components").GetProperty("schemas");
            var properties = schemas.GetProperty(nameof(ShortageLineResponse)).GetProperty("properties");
            foreach (var name in new[] { "requested", "fulfilled", "reserved", "openPurchase", "shortage" })
                Assert.Equal("string", properties.GetProperty(name).GetProperty("type").GetString());
            Assert.False(properties.TryGetProperty("demandCoverage", out _));
        }
        await db.Database.ExecuteSqlAsync($"DELETE FROM [identity].[UserRoles] WHERE UserId={fixture.Buyer.Id}", Token);
        using var revoked = await buyer.GetAsync(path, Token);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        return;

        HttpClient Client() => fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        async Task LoginAsync(HttpClient client, ApplicationUser user)
        {
            var csrf = await CsrfAsync(client);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest(Assert.IsType<string>(user.UserName), fixture.Password))
            };
            request.Headers.Add("X-XSRF-TOKEN", csrf);
            using var login = await client.SendAsync(request, Token);
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        }

        Task<string> SnapshotAsync() => db.Database.SqlQueryRaw<string>("""
            SELECT CONVERT(varchar(64), HASHBYTES('SHA2_256', CONCAT(
              (SELECT * FROM [procurement].[Requisitions] ORDER BY Id FOR JSON PATH),
              (SELECT * FROM [procurement].[RequisitionItems] ORDER BY Id FOR JSON PATH),
              (SELECT * FROM [inventory].[StockReservations] ORDER BY Id FOR JSON PATH),
              (SELECT * FROM [inventory].[StockBalances] ORDER BY WarehouseId,ProductId FOR JSON PATH),
              (SELECT * FROM [inventory].[StockMovements] ORDER BY Id FOR JSON PATH),
              (SELECT COUNT(*) FROM [system].[AuditLogs]),
              (SELECT COUNT(*) FROM [system].[DocumentCounters]),
              (SELECT COUNT(*) FROM [notification].[OutboxMessages]),
              (SELECT COUNT(*) FROM [system].[IdempotencyRecords]))),2) AS [Value]
            """).SingleAsync(Token);
    }
}
