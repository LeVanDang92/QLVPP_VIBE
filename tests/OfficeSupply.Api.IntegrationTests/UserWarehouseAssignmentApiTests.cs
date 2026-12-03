using System.Data.Common;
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
using OfficeSupply.Contracts.Administration;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Inventory;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class UserWarehouseAssignmentApiTests
{
    [Fact]
    public async Task ReplaceAssignments_PreservesScopeHistoryAndInvalidatesExistingSessions()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires VPP_VIBE_TEST_DB.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(connection).InitialCatalog);
        var failure = new AssignmentWriteFailure();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connection }));
            builder.ConfigureServices(services => services.AddDbContext<OfficeSupplyDbContext>(
                options => options.AddInterceptors(failure)));
        });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var token = TestContext.Current.CancellationToken;
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var prefix = "ASG-" + Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var password = Guid.NewGuid().ToString("N");
        var departmentA = new Department(prefix + "-A", "Department A", now, null);
        var departmentB = new Department(prefix + "-B", "Department B", now, null);
        var departmentC = new Department(prefix + "-C", "Department C", now, null);
        var employee = new Employee(prefix, "Department reader", prefix + "@example.test", departmentA, now, null);
        var admin = MakeUser("admin");
        var worker = MakeUser("worker");
        var departmentUser = MakeUser("dept", employee.Id);
        var plain = MakeUser("plain");
        var identityOnly = MakeUser("identity");
        var organizationOnly = MakeUser("organization");
        var identities = new[] { admin, worker, departmentUser, plain, identityOnly, organizationOnly };
        var actorIds = identities.Select(user => user.Id).ToArray();
        var warehouseA = new Warehouse(prefix + "-A", "Warehouse A", departmentA.Id, now, admin.Id);
        var warehouseB = new Warehouse(prefix + "-B", "Warehouse B", departmentB.Id, now, admin.Id);
        var inactive = new Warehouse(prefix + "-INACTIVE", "Inactive warehouse", null, now, admin.Id);
        var warehouseC = new Warehouse(prefix + "-C", "Warehouse C", departmentC.Id, now, admin.Id);
        inactive.Deactivate(now, admin.Id);
        var identityRole = new ApplicationRole { Name = prefix + "-identity", CreatedAt = now };
        var organizationRole = new ApplicationRole { Name = prefix + "-organization", CreatedAt = now };
        using var manager = Client(factory);
        using var secondManager = Client(factory);
        using var workerClient = Client(factory);
        using var departmentClient = Client(factory);
        using var plainClient = Client(factory);
        using var identityClient = Client(factory);
        using var organizationClient = Client(factory);
        try
        {
            db.Departments.AddRange(departmentA, departmentB);
            db.Employees.Add(employee);
            db.Warehouses.AddRange(warehouseA, warehouseB, inactive);
            await db.SaveChangesAsync(token);
            foreach (var user in identities)
            {
                Assert.True((await users.CreateAsync(user, password)).Succeeded);
            }

            Assert.True((await roles.CreateAsync(identityRole)).Succeeded);
            Assert.True((await roles.CreateAsync(organizationRole)).Succeeded);
            Assert.Equal(2, await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [identity].[RolePermissions] ([RoleId], [PermissionId], [Scope])
                SELECT {identityRole.Id}, [Id], N'All' FROM [identity].[Permissions] WHERE [Key] = N'identity.manage'
                UNION ALL
                SELECT {organizationRole.Id}, [Id], N'All' FROM [identity].[Permissions] WHERE [Key] = N'organization.manage';
                """, token));
            Assert.True((await users.AddToRoleAsync(admin, "SystemAdmin")).Succeeded);
            Assert.True((await users.AddToRoleAsync(worker, "WarehouseStaff")).Succeeded);
            Assert.True((await users.AddToRoleAsync(departmentUser, "DepartmentStaff")).Succeeded);
            Assert.True((await users.AddToRoleAsync(identityOnly, identityRole.Name!)).Succeeded);
            Assert.True((await users.AddToRoleAsync(organizationOnly, organizationRole.Name!)).Succeeded);
            var workerPath = UserPath(worker.Id);
            using var anonymous = await Replace(manager, worker.Id, [warehouseA.Id], null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            await LoginAsync(manager, admin, password, token);
            await LoginAsync(secondManager, admin, password, token);
            await LoginAsync(workerClient, worker, password, token);
            await LoginAsync(identityClient, identityOnly, password, token);
            await LoginAsync(organizationClient, organizationOnly, password, token);

            var initial = await Detail(manager, worker.Id);
            Assert.Empty(AssignmentIds(initial));
            var baseVersion = await PermissionVersion(worker.Id);
            var etag = Tag(initial.Version);
            using var deniedWorker = await Replace(workerClient, worker.Id, [warehouseA.Id], etag);
            using var deniedOrganization = await Replace(organizationClient, worker.Id, [warehouseA.Id], etag);
            Assert.Equal(HttpStatusCode.Forbidden, deniedWorker.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, deniedOrganization.StatusCode);
            await ExpectGet(workerClient, workerPath, HttpStatusCode.Forbidden);
            await ExpectGet(workerClient, "/api/v1/warehouses/" + warehouseA.Id, HttpStatusCode.NotFound);
            Assert.Empty((await WarehouseList(workerClient)).Items);

            await ExpectGet(identityClient, "/api/v1/warehouses", HttpStatusCode.Forbidden);
            await ExpectGet(identityClient, workerPath + "/warehouse-options", HttpStatusCode.NotFound);
            Assert.Null((await Detail(identityClient, worker.Id)).WarehouseAssignments);
            using var deniedTarget = await Replace(identityClient, worker.Id, [warehouseA.Id], etag);
            Assert.Equal(HttpStatusCode.NotFound, deniedTarget.StatusCode);
            var options = Assert.IsType<WarehouseAssignmentPageResponse>(await identityClient.GetFromJsonAsync<WarehouseAssignmentPageResponse>(
                $"{UserPath(plain.Id)}/warehouse-options?search={prefix}&page=2&pageSize=1", token));
            Assert.Equal(2, options.TotalCount);
            Assert.Equal(warehouseB.Id, Assert.Single(options.Items).WarehouseId);
            Assert.True(options.Items[0].IsActive);
            using var missing = await Replace(manager, Guid.NewGuid(), [], etag);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

            using var noCsrf = await manager.PostAsJsonAsync(workerPath + "/warehouses", new { warehouseIds = new[] { warehouseA.Id } }, token);
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
            using var missingVersion = await Replace(manager, worker.Id, [], null);
            Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
            using var missingKey = await SendAsync(manager, HttpMethod.Post, workerPath + "/warehouses",
                new { warehouseIds = Array.Empty<Guid>() }, null, etag, token);
            Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
            foreach (var malformed in new object[] { new { }, new { warehouseIds = (Guid[]?)null }, new { warehouseIds = new[] { warehouseA.Id, warehouseA.Id } },
                new { warehouseIds = new[] { Guid.Empty } }, new { warehouseIds = Array.Empty<Guid>(), permissionVersion = 1000 } })
            {
                using var rejected = await SendAsync(manager, HttpMethod.Post, workerPath + "/warehouses", malformed, Guid.NewGuid(), etag, token);
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            }

            var retryKey = Guid.NewGuid();
            using var firstChange = await Replace(manager, worker.Id, [warehouseA.Id, warehouseB.Id], etag, retryKey);
            var added = await ReadDetail(firstChange);
            Assert.Equal(new[] { warehouseA.Id, warehouseB.Id }.Order(), AssignmentIds(added));
            Assert.Equal(initial.RoleIds, added.RoleIds);
            Assert.Equal(baseVersion + 1, await PermissionVersion(worker.Id));
            using var replay = await Replace(manager, worker.Id, [warehouseB.Id, warehouseA.Id], etag, retryKey);
            Assert.Equal(added.Version, (await ReadDetail(replay)).Version);
            using var conflict = await Replace(manager, worker.Id, [warehouseA.Id], etag, retryKey);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            await ExpectGet(workerClient, "/api/v1/warehouses", HttpStatusCode.Unauthorized);
            await ExpectGet(secondManager, "/api/v1/auth/me", HttpStatusCode.OK);
            await LoginAsync(workerClient, worker, password, token);
            var visible = await WarehouseList(workerClient);
            Assert.Equal(2, visible.TotalCount);
            Assert.Equal(warehouseA.Id, Assert.Single(visible.Items).Id);
            Assert.Equal(1, (await WarehouseList(workerClient, $"departmentId={departmentB.Id}")).TotalCount);
            await ExpectGet(workerClient, "/api/v1/warehouses/" + warehouseB.Id, HttpStatusCode.OK);

            using var identical = await Replace(manager, worker.Id, [warehouseB.Id, warehouseA.Id], Tag(added.Version));
            Assert.Equal(added.Version, (await ReadDetail(identical)).Version);
            await ExpectGet(workerClient, "/api/v1/auth/me", HttpStatusCode.OK);
            using var invalidWarehouse = await Replace(manager, worker.Id, [warehouseB.Id, Guid.NewGuid()], Tag(added.Version));
            using var inactiveWarehouse = await Replace(manager, worker.Id, [inactive.Id], Tag(added.Version));
            Assert.Equal(HttpStatusCode.BadRequest, invalidWarehouse.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, inactiveWarehouse.StatusCode);
            Assert.Equal(AssignmentIds(added), AssignmentIds(await Detail(manager, worker.Id)));
            Assert.Equal(baseVersion + 1, await PermissionVersion(worker.Id));

            foreach (var statement in new[]
            {
                "UPDATE [identity].[Users]",
                "INSERT INTO [system].[AuditLogs]",
                "INSERT INTO [system].[IdempotencyRecords]"
            })
            {
                var failedKey = Guid.NewGuid();
                failure.Statement = statement;
                using var rolledBack = await Replace(manager, worker.Id, [warehouseA.Id], Tag(added.Version), failedKey);
                Assert.Equal(HttpStatusCode.InternalServerError, rolledBack.StatusCode);
                Assert.Null(failure.Statement);
                Assert.Equal(AssignmentIds(added), AssignmentIds(await Detail(manager, worker.Id)));
                Assert.Equal(baseVersion + 1, await PermissionVersion(worker.Id));
                Assert.Equal(0, await db.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM [system].[IdempotencyRecords]
                    WHERE [UserId] = {admin.Id} AND [Operation] = N'user.warehouses' AND [Key] = {failedKey.ToString("D")}
                    """).SingleAsync(token));
                await ExpectGet(workerClient, "/api/v1/auth/me", HttpStatusCode.OK);
            }

            var plainDetail = await Detail(identityClient, plain.Id);
            var plainKey = Guid.NewGuid();
            using var plainAssigned = await Replace(identityClient, plain.Id, [warehouseB.Id], Tag(plainDetail.Version), plainKey);
            Assert.Equal(warehouseB.Id, Assert.Single(AssignmentIds(await ReadDetail(plainAssigned))));
            await LoginAsync(plainClient, plain, password, token);
            var currentGrants = await Profile(plainClient);
            Assert.Empty(currentGrants.Permissions);
            await ExpectGet(plainClient, "/api/v1/warehouses", HttpStatusCode.Forbidden);
            var departmentDetail = await Detail(manager, departmentUser.Id);
            using var departmentAssignable = await Replace(manager, departmentUser.Id, [warehouseB.Id], Tag(departmentDetail.Version));
            await ReadDetail(departmentAssignable);
            await LoginAsync(departmentClient, departmentUser, password, token);
            Assert.Equal(warehouseA.Id, Assert.Single((await WarehouseList(departmentClient)).Items).Id);
            await ExpectGet(departmentClient, "/api/v1/warehouses/" + warehouseB.Id, HttpStatusCode.NotFound);

            var overlap = await Task.WhenAll(Replace(manager, worker.Id, [warehouseA.Id], Tag(added.Version)),
                Replace(secondManager, worker.Id, [warehouseB.Id], Tag(added.Version)));
            using var left = overlap[0];
            using var right = overlap[1];
            var winner = await ReadDetail(Assert.Single(overlap, reply => reply.IsSuccessStatusCode));
            Assert.Equal(HttpStatusCode.PreconditionFailed, Assert.Single(overlap, reply => !reply.IsSuccessStatusCode).StatusCode);
            var retained = Assert.Single(AssignmentIds(winner));
            var removed = retained == warehouseA.Id ? warehouseB.Id : warehouseA.Id;
            Assert.Equal(baseVersion + 2, await PermissionVersion(worker.Id));
            Assert.Equal(AssignmentIds(winner), AssignmentIds(await Detail(manager, worker.Id)));
            await ExpectGet(workerClient, "/api/v1/warehouses", HttpStatusCode.Unauthorized);
            await LoginAsync(workerClient, worker, password, token);
            await ExpectGet(workerClient, "/api/v1/warehouses/" + removed, HttpStatusCode.NotFound);
            await ExpectGet(workerClient, "/api/v1/warehouses/" + retained, HttpStatusCode.OK);
            using var historicalReplay = await Replace(manager, worker.Id, [warehouseB.Id, warehouseA.Id], etag, retryKey);
            Assert.Equal(added.Version, (await ReadDetail(historicalReplay)).Version);
            Assert.Equal(AssignmentIds(winner), AssignmentIds(await Detail(manager, worker.Id)));

            var logs = await db.AuditLogs.Where(log => log.Action == "user.warehouses" && log.ResourceId == worker.Id)
                .OrderBy(log => log.OccurredAt).ToArrayAsync(token);
            Assert.Equal(2, logs.Length);
            using var before = JsonDocument.Parse(logs[0].BeforeJson!);
            using var after = JsonDocument.Parse(logs[1].AfterJson!);
            Assert.Empty(before.RootElement.GetProperty("WarehouseIds").EnumerateArray());
            Assert.Equal(retained, Assert.Single(after.RootElement.GetProperty("WarehouseIds").EnumerateArray()).GetGuid());
            Assert.All(logs, log => Assert.Equal(admin.Id, log.ActorId));

            var warehouse = Assert.IsType<WarehouseResponse>(await manager.GetFromJsonAsync<WarehouseResponse>(
                "/api/v1/warehouses/" + retained, token));
            using var deactivateWarehouse = await SendAsync(secondManager, HttpMethod.Post, $"/api/v1/warehouses/{retained}/deactivate",
                new { }, Guid.NewGuid(), Tag(warehouse.Version), token);
            Assert.Equal(HttpStatusCode.OK, deactivateWarehouse.StatusCode);
            Assert.False(Assert.Single((await Detail(manager, worker.Id)).WarehouseAssignments!).IsActive);
            await ExpectGet(workerClient, "/api/v1/warehouses/" + retained, HttpStatusCode.NotFound);
            Assert.Empty((await WarehouseList(workerClient)).Items);
            using var removeAll = await Replace(manager, worker.Id, [], Tag(winner.Version));
            var cleared = await ReadDetail(removeAll);
            Assert.Empty(AssignmentIds(cleared));

            db.Departments.Add(departmentC);
            db.Warehouses.Add(warehouseC);
            await db.SaveChangesAsync(token);
            var warehouseToRetire = Assert.IsType<WarehouseResponse>(await manager.GetFromJsonAsync<WarehouseResponse>(
                "/api/v1/warehouses/" + warehouseC.Id, token));
            var warehouseRace = await Task.WhenAll(
                Replace(manager, worker.Id, [warehouseC.Id], Tag(cleared.Version)),
                SendAsync(secondManager, HttpMethod.Post, $"/api/v1/warehouses/{warehouseC.Id}/deactivate", new { },
                    Guid.NewGuid(), Tag(warehouseToRetire.Version), token));
            using var assignWhileRetiring = warehouseRace[0];
            using var retired = warehouseRace[1];
            Assert.Equal(HttpStatusCode.OK, retired.StatusCode);
            var afterWarehouseRace = await Detail(manager, worker.Id);
            if (assignWhileRetiring.IsSuccessStatusCode)
            {
                Assert.False(Assert.Single(afterWarehouseRace.WarehouseAssignments!).IsActive);
            }
            else
            {
                Assert.Equal(HttpStatusCode.BadRequest, assignWhileRetiring.StatusCode);
                Assert.Empty(AssignmentIds(afterWarehouseRace));
            }

            var roleVersion = await PermissionVersion(worker.Id);
            var roleRace = await Task.WhenAll(
                Replace(manager, worker.Id, [removed], Tag(afterWarehouseRace.Version)),
                SendAsync(secondManager, HttpMethod.Post, workerPath + "/roles", new { roleIds = Array.Empty<Guid>() },
                    Guid.NewGuid(), Tag(afterWarehouseRace.Version), token));
            using var assignmentResponse = roleRace[0];
            using var roleResponse = roleRace[1];
            Assert.Single(roleRace, response => response.IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.PreconditionFailed, Assert.Single(roleRace, response => !response.IsSuccessStatusCode).StatusCode);
            var afterRoleRace = await Detail(manager, worker.Id);
            Assert.Equal(roleVersion + 1, await PermissionVersion(worker.Id));
            if (assignmentResponse.IsSuccessStatusCode)
            {
                using var retriedRole = await SendAsync(secondManager, HttpMethod.Post, workerPath + "/roles",
                    new { roleIds = Array.Empty<Guid>() }, Guid.NewGuid(), Tag(afterRoleRace.Version), token);
                await ReadDetail(retriedRole);
            }
            else
            {
                using var retriedAssignment = await Replace(manager, worker.Id, [removed], Tag(afterRoleRace.Version));
                await ReadDetail(retriedAssignment);
            }
            var afterBoth = await Detail(manager, worker.Id);
            Assert.Empty(afterBoth.RoleIds!);
            Assert.Equal(removed, Assert.Single(AssignmentIds(afterBoth)));
            Assert.Equal(roleVersion + 2, await PermissionVersion(worker.Id));

            var inactiveTarget = await Detail(manager, plain.Id);
            var userRace = await Task.WhenAll(Replace(manager, plain.Id, [], Tag(inactiveTarget.Version)),
                SendAsync(secondManager, HttpMethod.Post, UserPath(plain.Id) + "/deactivate", new { },
                    Guid.NewGuid(), Tag(inactiveTarget.Version), token));
            using var removalResponse = userRace[0];
            using var userDeactivation = userRace[1];
            Assert.Single(userRace, response => response.IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.PreconditionFailed, Assert.Single(userRace, response => !response.IsSuccessStatusCode).StatusCode);
            var targetAfterRace = await Detail(manager, plain.Id);
            if (targetAfterRace.IsActive == true)
            {
                using var retriedDeactivation = await SendAsync(secondManager, HttpMethod.Post, UserPath(plain.Id) + "/deactivate",
                    new { }, Guid.NewGuid(), Tag(targetAfterRace.Version), token);
                await ReadDetail(retriedDeactivation);
                targetAfterRace = await Detail(manager, plain.Id);
            }
            var central = Assert.Single((await manager.GetFromJsonAsync<WarehousePageResponse>(
                "/api/v1/warehouses?warehouseKind=central&isActive=true", token))!.Items);
            using var deniedInactiveTarget = await Replace(manager, plain.Id, [central.Id], Tag(targetAfterRace.Version));
            Assert.Equal(HttpStatusCode.Conflict, deniedInactiveTarget.StatusCode);
            using var clearInactive = await Replace(manager, plain.Id, [], Tag(targetAfterRace.Version));
            Assert.Empty(AssignmentIds(await ReadDetail(clearInactive)));

            var identityDetail = await Detail(manager, identityOnly.Id);
            using var revokeIdentity = await SendAsync(manager, HttpMethod.Post, UserPath(identityOnly.Id) + "/roles",
                new { roleIds = Array.Empty<Guid>() }, Guid.NewGuid(), Tag(identityDetail.Version), token);
            await ReadDetail(revokeIdentity);
            await LoginAsync(identityClient, identityOnly, password, token);
            using var deniedReplay = await Replace(identityClient, plain.Id, [warehouseB.Id], Tag(plainDetail.Version), plainKey);
            Assert.Equal(HttpStatusCode.Forbidden, deniedReplay.StatusCode);

            var adminDetail = await Detail(manager, admin.Id);
            using var self = await Replace(manager, admin.Id, [removed], Tag(adminDetail.Version));
            await ReadDetail(self);
            await ExpectGet(manager, "/api/v1/auth/me", HttpStatusCode.Unauthorized);
            await ExpectGet(secondManager, "/api/v1/auth/me", HttpStatusCode.Unauthorized);
        }
        finally
        {
            foreach (var user in identities)
            {
                await db.Database.ExecuteSqlAsync($"DELETE FROM [identity].[UserWarehouseAssignments] WHERE [UserId] = {user.Id};", CancellationToken.None);
                await db.Database.ExecuteSqlAsync($"DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] = {user.Id};", CancellationToken.None);
            }
            await db.AuditLogs.Where(log => log.ActorId.HasValue && actorIds.Contains(log.ActorId.Value)).ExecuteDeleteAsync(CancellationToken.None);
            await db.Warehouses.Where(warehouse => warehouse.Id == warehouseA.Id || warehouse.Id == warehouseB.Id ||
                warehouse.Id == inactive.Id || warehouse.Id == warehouseC.Id)
                .ExecuteDeleteAsync(CancellationToken.None);
            await db.UserSessions.Where(session => actorIds.Contains(session.UserId)).ExecuteDeleteAsync(CancellationToken.None);
            await db.Users.Where(user => actorIds.Contains(user.Id)).ExecuteDeleteAsync(CancellationToken.None);
            await db.RolePermissions.Where(grant => grant.RoleId == identityRole.Id || grant.RoleId == organizationRole.Id)
                .ExecuteDeleteAsync(CancellationToken.None);
            await db.Roles.Where(role => role.Id == identityRole.Id || role.Id == organizationRole.Id).ExecuteDeleteAsync(CancellationToken.None);
            await db.Employees.Where(row => row.Id == employee.Id).ExecuteDeleteAsync(CancellationToken.None);
            await db.Departments.Where(row => row.Id == departmentA.Id || row.Id == departmentB.Id || row.Id == departmentC.Id)
                .ExecuteDeleteAsync(CancellationToken.None);
        }

        ApplicationUser MakeUser(string label, Guid? employeeId = null) => new()
        {
            UserName = $"{prefix}-{label}",
            Email = $"{prefix}-{label}@example.test",
            EmployeeId = employeeId,
            MustChangePassword = false,
            CreatedAt = now
        };

        Task<HttpResponseMessage> Replace(HttpClient client, Guid id, Guid[] warehouses, string? version, Guid? key = null) =>
            SendAsync(client, HttpMethod.Post, UserPath(id) + "/warehouses", new ReplaceUserWarehouseAssignmentsRequest(warehouses),
                key ?? Guid.NewGuid(), version, token);

        async Task<AdministrationDetailResponse> Detail(HttpClient client, Guid id) =>
            Assert.IsType<AdministrationDetailResponse>(await client.GetFromJsonAsync<AdministrationDetailResponse>(UserPath(id), token));

        async Task<AdministrationDetailResponse> ReadDetail(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = Assert.IsType<AdministrationDetailResponse>(await response.Content.ReadFromJsonAsync<AdministrationDetailResponse>(token));
            Assert.Equal(Tag(result.Version), response.Headers.ETag?.Tag);
            return result;
        }

        async Task<WarehousePageResponse> WarehouseList(HttpClient client, string filter = "") =>
            Assert.IsType<WarehousePageResponse>(await client.GetFromJsonAsync<WarehousePageResponse>(
                $"/api/v1/warehouses?search={prefix}&pageSize=1&{filter}", token));

        async Task<CurrentUserResponse> Profile(HttpClient client) =>
            Assert.IsType<CurrentUserResponse>(await client.GetFromJsonAsync<CurrentUserResponse>("/api/v1/auth/me", token));

        Task<long> PermissionVersion(Guid id) => db.Users.Where(user => user.Id == id).Select(user => user.PermissionVersion).SingleAsync(token);

        async Task ExpectGet(HttpClient client, string path, HttpStatusCode status)
        {
            using var response = await client.GetAsync(path, token);
            Assert.Equal(status, response.StatusCode);
        }
    }

    private static Guid[] AssignmentIds(AdministrationDetailResponse result) =>
        Assert.IsType<WarehouseAssignmentResponse[]>(result.WarehouseAssignments).Select(item => item.WarehouseId).Order().ToArray();

    private static string UserPath(Guid id) => $"/api/v1/users/{id}";
    private static string Tag(string version) => $"\"{version}\"";

    private sealed class AssignmentWriteFailure : DbCommandInterceptor
    {
        public string? Statement { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Statement is { } statement && command.CommandText.Contains(statement, StringComparison.Ordinal))
            {
                Statement = null;
                command.CommandText = "THROW 51060, 'Simulated assignment persistence failure.', 1;\n" + command.CommandText;
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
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
