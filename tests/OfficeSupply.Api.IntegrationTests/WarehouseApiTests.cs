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
using OfficeSupply.Contracts.Inventory;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class WarehouseApiTests
{
    private const string Route = "/api/v1/warehouses";

    [Fact]
    public async Task WarehouseMetadata_RespectsPermissionScopesAndPreservesAuditedHistory()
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
        var prefix = "WH-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var password = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var departments = Enumerable.Range(0, 6).Select(index => new Department($"{prefix}-{index}", $"Warehouse test {index}", now, null)).ToArray();
        departments[5].Deactivate(now, null);
        var employee = new Employee(prefix, "Department reader", $"{prefix}@example.test", departments[0], now, null);
        var adminEmployee = new Employee(prefix + "-S", "Department administrator", $"{prefix}-S@example.test", departments[0], now, null);
        var administrator = MakeUser("admin");
        var departmental = MakeUser("department", employee.Id);
        var assigned = MakeUser("assigned");
        var catalogOnly = MakeUser("catalog");
        var assignedAll = MakeUser("all");
        var scopedAdmin = MakeUser("scoped", adminEmployee.Id);
        var catalogRole = new ApplicationRole { Name = prefix + "-catalog", CreatedAt = now };
        var scopedRole = new ApplicationRole { Name = prefix + "-organization", CreatedAt = now };
        var userIds = new[] { administrator.Id, departmental.Id, assigned.Id, catalogOnly.Id, assignedAll.Id, scopedAdmin.Id };
        var departmentIds = departments.Select(department => department.Id).ToArray();
        using var admin = Client(factory);
        using var separateAdminSession = Client(factory);
        using var departmentReader = Client(factory);
        using var assignedReader = Client(factory);
        using var unrelatedReader = Client(factory);
        using var companyReader = Client(factory);
        using var departmentAdmin = Client(factory);
        try
        {
            db.Departments.AddRange(departments);
            db.Employees.AddRange(employee, adminEmployee);
            await db.SaveChangesAsync(ct);
            foreach (var user in new[] { administrator, departmental, assigned, catalogOnly, assignedAll, scopedAdmin })
            {
                Assert.True((await users.CreateAsync(user, password)).Succeeded);
            }

            Assert.True((await roles.CreateAsync(catalogRole)).Succeeded);
            Assert.True((await roles.CreateAsync(scopedRole)).Succeeded);
            Assert.Equal(2, await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [identity].[RolePermissions] ([RoleId],[PermissionId],[Scope])
                SELECT {catalogRole.Id}, [Id], N'All' FROM [identity].[Permissions] WHERE [Key]=N'catalog.view'
                UNION ALL
                SELECT {scopedRole.Id}, [Id], N'Department' FROM [identity].[Permissions] WHERE [Key]=N'organization.manage';
                """, ct));
            Assert.True((await users.AddToRoleAsync(administrator, "SystemAdmin")).Succeeded);
            Assert.True((await users.AddToRolesAsync(departmental, ["DepartmentStaff", catalogRole.Name!])).Succeeded);
            Assert.True((await users.AddToRolesAsync(assigned, ["WarehouseStaff", catalogRole.Name!])).Succeeded);
            Assert.True((await users.AddToRoleAsync(catalogOnly, catalogRole.Name!)).Succeeded);
            Assert.True((await users.AddToRoleAsync(assignedAll, "PurchasingStaff")).Succeeded);
            Assert.True((await users.AddToRoleAsync(scopedAdmin, scopedRole.Name!)).Succeeded);

            await ExpectGet(admin, Route, HttpStatusCode.Unauthorized);
            using var apiDocument = await admin.GetFromJsonAsync<JsonDocument>("/openapi/v1.json", ct);
            var paths = Assert.IsType<JsonDocument>(apiDocument).RootElement.GetProperty("paths");
            Assert.True(paths.GetProperty(Route).TryGetProperty("get", out _));
            Assert.True(paths.GetProperty(Route).GetProperty("post").GetProperty("responses").TryGetProperty("201", out _));
            Assert.True(paths.GetProperty(Route + "/{id}").TryGetProperty("get", out _));
            Assert.True(paths.GetProperty(Route + "/{id}").TryGetProperty("put", out _));
            Assert.True(paths.GetProperty(Route + "/{id}/deactivate").TryGetProperty("post", out _));
            await LoginAsync(admin, administrator, password, ct);
            await LoginAsync(separateAdminSession, administrator, password, ct);
            await LoginAsync(departmentReader, departmental, password, ct);
            await LoginAsync(assignedReader, assigned, password, ct);
            await LoginAsync(unrelatedReader, catalogOnly, password, ct);
            await LoginAsync(companyReader, assignedAll, password, ct);
            await LoginAsync(departmentAdmin, scopedAdmin, password, ct);

            var profile = Assert.IsType<CurrentUserResponse>(await admin.GetFromJsonAsync<CurrentUserResponse>("/api/v1/auth/me", ct));
            Assert.DoesNotContain(profile.Permissions, grant => grant.Permission == "inventory.view");
            await ExpectGet(admin, Route, HttpStatusCode.OK);
            Assert.Equal(0, (await List(assignedReader, "")).TotalCount);
            await ExpectGet(unrelatedReader, Route, HttpStatusCode.Forbidden);
            var create = new WarehouseCreateRequest(prefix + "-A", "Warehouse alpha", departments[0].Id);
            using var noCsrf = await admin.PostAsJsonAsync(Route, create, ct);
            await ExpectProblem(noCsrf, HttpStatusCode.BadRequest, "CSRF_INVALID");
            using var wrongCsrf = await SendAsync(admin, HttpMethod.Post, Route, create, Guid.NewGuid(), null, ct, invalidAntiforgery: true);
            await ExpectProblem(wrongCsrf, HttpStatusCode.BadRequest, "CSRF_INVALID");
            using var missingDepartment = await Create(admin, create with { DepartmentId = Guid.NewGuid() });
            await ExpectProblem(missingDepartment, HttpStatusCode.BadRequest, "INVALID_WAREHOUSE_DEPARTMENT");
            using var emptyDepartment = await Create(admin, create with { DepartmentId = Guid.Empty });
            await ExpectProblem(emptyDepartment, HttpStatusCode.BadRequest, "INVALID_WAREHOUSE_DEPARTMENT");
            using var inactiveDepartment = await Create(admin, create with { DepartmentId = departments[5].Id });
            await ExpectProblem(inactiveDepartment, HttpStatusCode.BadRequest, "INVALID_WAREHOUSE_DEPARTMENT");
            using var centralDenied = await Create(departmentAdmin, create with { DepartmentId = null });
            Assert.Equal(HttpStatusCode.Forbidden, centralDenied.StatusCode);
            using var foreignDepartment = await Create(departmentAdmin, create with { DepartmentId = departments[1].Id });
            Assert.Equal(HttpStatusCode.NotFound, foreignDepartment.StatusCode);
            using var readerCreate = await Create(departmentReader, create);
            Assert.Equal(HttpStatusCode.Forbidden, readerCreate.StatusCode);

            var key = Guid.NewGuid();
            var untrustedId = Guid.NewGuid();
            using var created = await Create(departmentAdmin, new
            {
                code = $" {create.Code.ToLowerInvariant()} ",
                create.Name,
                create.DepartmentId,
                id = untrustedId,
                isActive = false
            }, key);
            var first = await ReadWarehouse(created, HttpStatusCode.Created);
            Assert.Equal(create.Code, first.Code);
            Assert.NotEqual(untrustedId, first.Id);
            Assert.True(first.IsActive);
            Assert.Equal(departments[0].Name, first.DepartmentName);
            Assert.EndsWith($"/{first.Id}", created.Headers.Location?.ToString());
            using var payload = JsonDocument.Parse(await created.Content.ReadAsStringAsync(ct));
            Assert.Equal(9, payload.RootElement.EnumerateObject().Count());
            using var replay = await Create(departmentAdmin, create, key);
            Assert.Equal(first, await ReadWarehouse(replay, HttpStatusCode.Created));
            using var keyConflict = await Create(departmentAdmin, create with { Name = "Changed" }, key);
            await ExpectProblem(keyConflict, HttpStatusCode.Conflict, "IDEMPOTENCY_CONFLICT");

            var sameDepartment = create with { Code = prefix + "-B", DepartmentId = departments[1].Id };
            var pair = await Task.WhenAll(Create(admin, sameDepartment),
                Create(separateAdminSession, sameDepartment with { Code = prefix + "-C" }));
            var foreign = await ReadRace(pair, "DEPARTMENT_WAREHOUSE_ALREADY_ACTIVE");
            var sharedCode = create with { Code = prefix + "-SHARED", DepartmentId = departments[2].Id };
            var duplicatePair = await Task.WhenAll(Create(admin, sharedCode),
                Create(separateAdminSession, sharedCode with { Code = sharedCode.Code.ToLowerInvariant(), DepartmentId = departments[3].Id }));
            await ReadRace(duplicatePair, "DUPLICATE_VALUE");

            var firstPath = $"{Route}/{first.Id}";
            var foreignPath = $"{Route}/{foreign.Id}";
            await ExpectGet(departmentReader, firstPath, HttpStatusCode.OK);
            await ExpectGet(departmentReader, foreignPath, HttpStatusCode.NotFound);
            await ExpectGet(departmentAdmin, foreignPath, HttpStatusCode.NotFound);
            await ExpectGet(companyReader, foreignPath, HttpStatusCode.OK);
            var page = await List(departmentReader, $"search={prefix}&warehouseKind=departmental&pageSize=1");
            Assert.Equal(1, page.TotalCount);
            Assert.Equal(first.Id, Assert.Single(page.Items).Id);
            Assert.Equal(0, (await List(departmentReader, $"departmentId={departments[1].Id}")).TotalCount);
            Assert.Equal(0, (await List(departmentReader, "warehouseKind=central")).TotalCount);
            Assert.Equal(3, (await List(companyReader, $"search={prefix}&sort=-name&page=2&pageSize=1")).TotalCount);
            await ExpectGet(admin, $"{Route}?warehouseKind=unknown", HttpStatusCode.BadRequest);
            await ExpectGet(admin, $"{Route}?pageSize=101", HttpStatusCode.BadRequest);

            var invalidFk = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"""
                INSERT INTO [inventory].[Warehouses] ([Id],[Code],[Name],[DepartmentId],[IsActive],[CreatedAt])
                VALUES ({Guid.NewGuid()},{prefix + "-FK"},N'Invalid FK',{Guid.NewGuid()},0,{now});
                """, ct));
            Assert.Equal(547, invalidFk.Number);
            var restrict = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"""
                DELETE FROM [organization].[Departments] WHERE [Id]={departments[1].Id};
                """, ct));
            Assert.Equal(547, restrict.Number);
            var duplicateCode = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"""
                INSERT INTO [inventory].[Warehouses] ([Id],[Code],[Name],[DepartmentId],[IsActive],[CreatedAt])
                VALUES ({Guid.NewGuid()},{first.Code.ToLowerInvariant()},N'Duplicate code',{first.DepartmentId},0,{now});
                """, ct));
            Assert.Equal(2601, duplicateCode.Number);

            var update = new WarehouseUpdateRequest(first.Code, "Updated alpha");
            using var readerUpdate = await SendAsync(departmentReader, HttpMethod.Put, firstPath, update, null, Tag(first), ct);
            Assert.Equal(HttpStatusCode.Forbidden, readerUpdate.StatusCode);
            using var readerDeactivate = await SendAsync(departmentReader, HttpMethod.Post, firstPath + "/deactivate", new { }, Guid.NewGuid(), Tag(first), ct);
            Assert.Equal(HttpStatusCode.Forbidden, readerDeactivate.StatusCode);
            using var foreignUpdate = await SendAsync(departmentAdmin, HttpMethod.Put, foreignPath, update, null, Tag(foreign), ct);
            Assert.Equal(HttpStatusCode.NotFound, foreignUpdate.StatusCode);
            using var missingVersion = await SendAsync(admin, HttpMethod.Put, firstPath, update, null, null, ct);
            Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
            using var overpost = await SendAsync(admin, HttpMethod.Put, firstPath,
                new { update.Code, update.Name, DepartmentId = departments[1].Id }, null, Tag(first), ct);
            Assert.Equal(HttpStatusCode.BadRequest, overpost.StatusCode);
            using var updated = await SendAsync(departmentAdmin, HttpMethod.Put, firstPath, update, null, Tag(first), ct);
            var edit = await ReadWarehouse(updated, HttpStatusCode.OK);
            Assert.Equal(update.Name, edit.Name);
            Assert.Equal(first.DepartmentId, edit.DepartmentId);
            Assert.NotEqual(first.Version, edit.Version);
            using var stale = await SendAsync(admin, HttpMethod.Put, firstPath, update, null, Tag(first), ct);
            await ExpectProblem(stale, HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");

            var deactivationKey = Guid.NewGuid();
            using var deactivated = await SendAsync(departmentAdmin, HttpMethod.Post, firstPath + "/deactivate", new { }, deactivationKey, Tag(edit), ct);
            var inactive = await ReadWarehouse(deactivated, HttpStatusCode.OK);
            Assert.False(inactive.IsActive);
            using var deactivateReplay = await SendAsync(departmentAdmin, HttpMethod.Post, firstPath + "/deactivate", new { }, deactivationKey, Tag(edit), ct);
            Assert.Equal(inactive, await ReadWarehouse(deactivateReplay, HttpStatusCode.OK));
            using var deactivateAgain = await SendAsync(departmentAdmin, HttpMethod.Post, firstPath + "/deactivate", new { }, Guid.NewGuid(), Tag(inactive), ct);
            Assert.Equal(inactive, await ReadWarehouse(deactivateAgain, HttpStatusCode.OK));
            using var reuseCode = await Create(admin, create with { Code = first.Code.ToLowerInvariant() });
            await ExpectProblem(reuseCode, HttpStatusCode.Conflict, "DUPLICATE_VALUE");
            using var replacement = await Create(departmentAdmin, create with { Code = prefix + "-REPLACE" });
            var replacementItem = await ReadWarehouse(replacement, HttpStatusCode.Created);
            Assert.True(replacementItem.IsActive);
            Assert.Equal(inactive.Id, Assert.Single((await List(departmentReader, $"search={prefix}&isActive=false")).Items).Id);
            Assert.Equal(2, (await List(departmentReader, $"search={prefix}")).TotalCount);

            var logs = await db.AuditLogs.AsNoTracking().Where(log => log.ResourceId == first.Id)
                .OrderBy(log => log.OccurredAt).Select(log => new { log.Action, log.BeforeJson, log.AfterJson, log.ActorId }).ToArrayAsync(ct);
            Assert.Equal(new[] { "warehouse.create", "warehouse.update", "warehouse.deactivate" }, logs.Select(log => log.Action));
            Assert.All(logs, log => Assert.Equal(scopedAdmin.Id, log.ActorId));
            using var oldState = JsonDocument.Parse(logs[2].BeforeJson!);
            using var newState = JsonDocument.Parse(logs[2].AfterJson!);
            Assert.True(oldState.RootElement.GetProperty("IsActive").GetBoolean());
            Assert.False(newState.RootElement.GetProperty("IsActive").GetBoolean());
            Assert.Equal(first.DepartmentId, newState.RootElement.GetProperty("DepartmentId").GetGuid());
            Assert.Equal(4, await db.AuditLogs.CountAsync(log => log.ResourceType == "Warehouse" && log.Action == "warehouse.create" &&
                log.ActorId.HasValue && userIds.Contains(log.ActorId.Value), ct));

            var finalInput = create with { Code = prefix + "-FINAL" };
            var overlap = await Task.WhenAll(
                SendAsync(admin, HttpMethod.Post, $"{Route}/{replacementItem.Id}/deactivate", new { }, Guid.NewGuid(),
                    Tag(replacementItem), ct),
                Create(separateAdminSession, finalInput));
            using var retired = overlap[0];
            using var competingCreate = overlap[1];
            Assert.False((await ReadWarehouse(retired, HttpStatusCode.OK)).IsActive);
            if (competingCreate.StatusCode == HttpStatusCode.Conflict)
            {
                await ExpectProblem(competingCreate, HttpStatusCode.Conflict, "DEPARTMENT_WAREHOUSE_ALREADY_ACTIVE");
                using var final = await Create(admin, finalInput);
                Assert.True((await ReadWarehouse(final, HttpStatusCode.Created)).IsActive);
            }
            else
            {
                Assert.True((await ReadWarehouse(competingCreate, HttpStatusCode.Created)).IsActive);
            }

            var departmentHistory = await List(departmentReader, $"search={prefix}&departmentId={departments[0].Id}");
            Assert.Single(departmentHistory.Items, row => row.IsActive);
            Assert.Equal(2, departmentHistory.Items.Count(row => !row.IsActive));

            var central = create with { Code = prefix + "-CENTRAL", DepartmentId = null };
            if (await db.Warehouses.AnyAsync(row => row.DepartmentId == null && row.IsActive, ct))
            {
                using var blockedBySeed = await Create(admin, central);
                await ExpectProblem(blockedBySeed, HttpStatusCode.Conflict, "CENTRAL_WAREHOUSE_ALREADY_ACTIVE");
            }
            else
            {
                var centralRace = await Task.WhenAll(Create(admin, central),
                    Create(separateAdminSession, central with { Code = prefix + "-CENTRAL-2" }));
                var winner = await ReadRace(centralRace, "CENTRAL_WAREHOUSE_ALREADY_ACTIVE");
                Assert.Null(winner.DepartmentId);
                Assert.Equal(winner.Id, Assert.Single((await List(companyReader, $"search={prefix}&warehouseKind=central")).Items).Id);
                using var deactivatedCentral = await SendAsync(admin, HttpMethod.Post, $"{Route}/{winner.Id}/deactivate",
                    new { }, Guid.NewGuid(), Tag(winner), ct);
                Assert.False((await ReadWarehouse(deactivatedCentral, HttpStatusCode.OK)).IsActive);
                using var replacedCentral = await Create(admin, central with { Code = prefix + "-CENTRAL-3" });
                Assert.Null((await ReadWarehouse(replacedCentral, HttpStatusCode.Created)).DepartmentId);
            }

            Assert.True((await users.RemoveFromRoleAsync(scopedAdmin, scopedRole.Name!)).Succeeded);
            Assert.True((await users.UpdateSecurityStampAsync(scopedAdmin)).Succeeded);
            await LoginAsync(departmentAdmin, scopedAdmin, password, ct);
            using var revoked = await Create(departmentAdmin, create, key);
            Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        }
        finally
        {
            // Restrict cleanup to this fixture's generated identities and warehouse prefix.
            var warehouseIds = db.Warehouses.Where(row => row.CreatedBy.HasValue && userIds.Contains(row.CreatedBy.Value)
                && row.Code.StartsWith(prefix)).Select(row => row.Id);
            await db.AuditLogs.Where(row => row.ActorId.HasValue && userIds.Contains(row.ActorId.Value)).ExecuteDeleteAsync(CancellationToken.None);
            foreach (var id in userIds)
            {
                await db.Database.ExecuteSqlAsync($"DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] = {id};", CancellationToken.None);
            }

            await db.Warehouses.Where(row => warehouseIds.Contains(row.Id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.UserSessions.Where(row => userIds.Contains(row.UserId)).ExecuteDeleteAsync(CancellationToken.None);
            await db.Users.Where(row => userIds.Contains(row.Id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.RolePermissions.Where(row => row.RoleId == catalogRole.Id || row.RoleId == scopedRole.Id).ExecuteDeleteAsync(CancellationToken.None);
            await db.Roles.Where(row => row.Id == catalogRole.Id || row.Id == scopedRole.Id).ExecuteDeleteAsync(CancellationToken.None);
            await db.Employees.Where(row => row.Id == employee.Id || row.Id == adminEmployee.Id).ExecuteDeleteAsync(CancellationToken.None);
            await db.Departments.Where(row => departmentIds.Contains(row.Id)).ExecuteDeleteAsync(CancellationToken.None);
        }

        ApplicationUser MakeUser(string label, Guid? employeeId = null) => new()
        {
            UserName = $"{prefix}-{label}",
            Email = $"{prefix}-{label}@example.test",
            EmployeeId = employeeId,
            MustChangePassword = false,
            CreatedAt = now
        };

        Task<HttpResponseMessage> Create(HttpClient client, object body, Guid? key = null) =>
            SendAsync(client, HttpMethod.Post, Route, body, key ?? Guid.NewGuid(), null, ct);

        async Task ExpectGet(HttpClient client, string path, HttpStatusCode status)
        {
            using var response = await client.GetAsync(path, ct);
            Assert.Equal(status, response.StatusCode);
        }

        async Task<WarehousePageResponse> List(HttpClient client, string query) =>
            Assert.IsType<WarehousePageResponse>(await client.GetFromJsonAsync<WarehousePageResponse>($"{Route}?{query}", ct));

        async Task<WarehouseResponse> ReadWarehouse(HttpResponseMessage response, HttpStatusCode status)
        {
            Assert.Equal(status, response.StatusCode);
            var item = Assert.IsType<WarehouseResponse>(await response.Content.ReadFromJsonAsync<WarehouseResponse>(ct));
            Assert.Equal(Tag(item), response.Headers.ETag?.Tag);
            return item;
        }

        async Task<WarehouseResponse> ReadRace(HttpResponseMessage[] results, string code)
        {
            using var firstResult = results[0];
            using var secondResult = results[1];
            var winner = Assert.Single(results, result => result.IsSuccessStatusCode);
            await ExpectProblem(Assert.Single(results, result => !result.IsSuccessStatusCode), HttpStatusCode.Conflict, code);
            return await ReadWarehouse(winner, HttpStatusCode.Created);
        }

        async Task ExpectProblem(HttpResponseMessage response, HttpStatusCode status, string code)
        {
            Assert.Equal(status, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
        }
    }

    private static string Tag(WarehouseResponse item) => $"\"{item.Version}\"";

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
