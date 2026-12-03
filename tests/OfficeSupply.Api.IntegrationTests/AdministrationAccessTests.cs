using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Net.Http.Headers;
using OfficeSupply.Contracts.Administration;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class AdministrationAccessTests
{
    [Fact]
    public async Task Administration_UsesCurrentPermissionScopeBeforeProjectingResults()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires VPP_VIBE_TEST_DB.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(connection).InitialCatalog);
        using var setup = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connection })));
        await using var scope = setup.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var token = TestContext.Current.CancellationToken;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var suffix = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var department = new Department($"D-{suffix}", "Test permitted " + suffix, now, null);
        var other = new Department($"O-{suffix}", "Test outside " + suffix, now, null);
        var employee = new Employee($"E-{suffix}", "Test employee " + suffix, $"user-{suffix}@example.test",
            department, now, null);
        db.AddRange(department, other, employee);
        await db.SaveChangesAsync(token);

        var scopedRole = new ApplicationRole { Name = "TEST-SCOPED-" + suffix, CreatedAt = now };
        Assert.True((await roles.CreateAsync(scopedRole)).Succeeded);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO [identity].[RolePermissions] ([RoleId], [PermissionId], [Scope])
            SELECT {scopedRole.Id}, [Id], CASE [Key]
              WHEN 'organization.manage' THEN 'Department'
              WHEN 'identity.manage' THEN 'Own' ELSE 'All' END
            FROM [identity].[Permissions]
            WHERE [Key] IN ('organization.manage', 'identity.manage', 'finance.view');
            """, token);

        var scopedName = "scoped-" + suffix;
        var globalName = "global-" + suffix;
        var password = Guid.NewGuid().ToString("N");
        var scopedUser = new ApplicationUser
        {
            UserName = scopedName,
            Email = employee.Email,
            EmployeeId = employee.Id,
            MustChangePassword = false,
            CreatedAt = now
        };
        var globalUser = new ApplicationUser
        {
            UserName = globalName,
            Email = $"{globalName}@example.test",
            MustChangePassword = false,
            CreatedAt = now
        };
        Assert.True((await users.CreateAsync(scopedUser, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(scopedUser, "TEST-SCOPED-" + suffix)).Succeeded);
        Assert.True((await users.AddToRoleAsync(scopedUser, "DepartmentManager")).Succeeded);
        Assert.True((await users.CreateAsync(globalUser, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(globalUser, "SystemAdmin")).Succeeded);
        db.DepartmentManagers.Add(new DepartmentManager(department.Id, scopedUser.Id));
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();

        using var factory = setup.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<OfficeSupplyDbContext>();
            services.AddSingleton(db);
        }));
        using var scoped = CreateClient(factory);
        using var global = CreateClient(factory);
        using var anonymousResponse = await scoped.GetAsync("/api/v1/departments", token);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
        await LoginAsync(scoped, scopedName, password, token);
        using var denied = await scoped.GetAsync("/api/v1/users", token);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var filtered = await scoped.GetFromJsonAsync<AdministrationPageResponse>(
            $"/api/v1/departments?search={suffix}&pageSize=1&sort=-name", token);
        Assert.NotNull(filtered);
        Assert.Equal(1, filtered.TotalCount);
        Assert.Equal(department.Id, Assert.Single(filtered.Items).Id);
        using var outside = await scoped.GetAsync($"/api/v1/departments/{other.Id}/managers", token);
        Assert.Equal(HttpStatusCode.NotFound, outside.StatusCode);
        using var allowed = await scoped.GetAsync($"/api/v1/departments/{department.Id}/managers", token);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        var managers = await allowed.Content.ReadFromJsonAsync<DepartmentManagersResponse>(token);
        Assert.NotNull(managers);
        Assert.Equal(scopedUser.Id, Assert.Single(managers.ManagerUserIds));
        Assert.Equal(scopedUser.Id, Assert.Single(Assert.IsType<AdministrationPageResponse>(managers.Candidates).Items).Id);
        Assert.Equal($"\"{managers.Version}\"", allowed.Headers.ETag?.Tag);

        var initialTag = Assert.IsType<string>(allowed.Headers.ETag?.Tag);
        using var missingVersion = await ReplaceAsync(scoped, department.Id, null, [], token);
        Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
        using var wrongDepartment = await ReplaceAsync(scoped, other.Id, initialTag, [], token);
        Assert.Equal(HttpStatusCode.NotFound, wrongDepartment.StatusCode);
        using var invalidManager = await ReplaceAsync(scoped, department.Id, initialTag, [globalUser.Id], token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidManager.StatusCode);
        using var removed = await ReplaceAsync(scoped, department.Id, initialTag, [], token);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var nextTag = Assert.IsType<string>(removed.Headers.ETag?.Tag);
        Assert.NotEqual(initialTag, nextTag);
        using var stale = await ReplaceAsync(scoped, department.Id, initialTag, [scopedUser.Id], token);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var restored = await ReplaceAsync(scoped, department.Id, nextTag, [scopedUser.Id], token);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        var changes = await db.AuditLogs.AsNoTracking().Where(log => log.ResourceId == department.Id)
            .OrderBy(log => log.OccurredAt).ThenBy(log => log.Id).ToArrayAsync(token);
        Assert.Equal(2, changes.Length);
        Assert.All(changes, log => Assert.Equal(scopedUser.Id, log.ActorId));
        Assert.All(changes, log => Assert.Equal("department.managers.replace", log.Action));
        Assert.Contains(scopedUser.Id.ToString(), changes[0].BeforeJson);
        Assert.Equal("[]", changes[0].AfterJson);

        await LoginAsync(global, globalName, password, token);
        var directory = await global.GetFromJsonAsync<AdministrationPageResponse>(
            $"/api/v1/users?search={suffix}&pageSize=1", token);
        Assert.NotNull(directory);
        Assert.Equal(2, directory.TotalCount);
        Assert.Single(directory.Items);
        using var invalidQuery = await global.GetAsync("/api/v1/roles?pageSize=101", token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidQuery.StatusCode);

        using var deniedAudit = await scoped.GetAsync("/api/v1/audit-logs", token);
        Assert.Equal(HttpStatusCode.Forbidden, deniedAudit.StatusCode);
        var key = Guid.NewGuid();
        var name = "added-" + suffix;
        var createUser = new CreateUserRequest(name, $"{name}@example.test", password, null);
        using var created = await MutateAsync(global, HttpMethod.Post, "/api/v1/users", createUser, null, key, token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var added = Assert.IsType<AdministrationDetailResponse>(await created.Content.ReadFromJsonAsync<AdministrationDetailResponse>(token));
        Assert.Contains(added.Id.ToString(), created.Headers.Location?.OriginalString);
        using var replay = await MutateAsync(global, HttpMethod.Post, "/api/v1/users", createUser, null, key, token);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(created.Headers.ETag, replay.Headers.ETag);
        using var differentPassword = await MutateAsync(global, HttpMethod.Post, "/api/v1/users",
            createUser with { InitialPassword = Guid.NewGuid().ToString("N") }, null, key, token);
        Assert.Equal(HttpStatusCode.Conflict, differentPassword.StatusCode);
        using var duplicate = await MutateAsync(global, HttpMethod.Post, "/api/v1/users",
            createUser, null, Guid.NewGuid(), token);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var roleResponse = await MutateAsync(global, HttpMethod.Post, "/api/v1/roles",
            new RoleRequest("Added-" + suffix), null, Guid.NewGuid(), token);
        Assert.Equal(HttpStatusCode.Created, roleResponse.StatusCode);
        var role = Assert.IsType<AdministrationDetailResponse>(await roleResponse.Content.ReadFromJsonAsync<AdministrationDetailResponse>(token));
        var permissionPath = $"/api/v1/roles/{role.Id}/permissions";
        var roleTag = roleResponse.Headers.ETag?.Tag;
        using var badKey = await MutateAsync(global, HttpMethod.Put, permissionPath,
            new ReplaceRolePermissionsRequest([new("nonexistent.permission", "All")]), roleTag, null, token);
        Assert.Equal(HttpStatusCode.BadRequest, badKey.StatusCode);
        using var permissionUpdate = await MutateAsync(global, HttpMethod.Put, permissionPath,
            new ReplaceRolePermissionsRequest([new("catalog.view", "All")]), roleTag, null, token);
        Assert.Equal(HttpStatusCode.OK, permissionUpdate.StatusCode);
        using var stalePermissionUpdate = await MutateAsync(global, HttpMethod.Put, permissionPath,
            new ReplaceRolePermissionsRequest([]), roleTag, null, token);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stalePermissionUpdate.StatusCode);

        using var scopedEmployee = await scoped.GetAsync($"/api/v1/employees/{employee.Id}", token);
        Assert.Equal(HttpStatusCode.OK, scopedEmployee.StatusCode);
        using var moveOutside = await MutateAsync(scoped, HttpMethod.Put, $"/api/v1/employees/{employee.Id}",
            new EmployeeRequest(employee.Code, employee.Name, employee.Email, other.Id), scopedEmployee.Headers.ETag?.Tag, null, token);
        Assert.Equal(HttpStatusCode.NotFound, moveOutside.StatusCode);
        using var departmentCreate = await MutateAsync(global, HttpMethod.Post, "/api/v1/departments",
            new DepartmentRequest("NEW-" + suffix, "Department " + suffix), null, Guid.NewGuid(), token);
        Assert.Equal(HttpStatusCode.Created, departmentCreate.StatusCode);
        using var departmentDeactivate = await MutateAsync(global, HttpMethod.Post, $"/api/v1/departments/{department.Id}/deactivate",
            new object(), restored.Headers.ETag?.Tag, Guid.NewGuid(), token);
        Assert.Equal(HttpStatusCode.Conflict, departmentDeactivate.StatusCode);
        using var unassigned = await ReplaceAsync(global, department.Id, restored.Headers.ETag?.Tag, [], token);
        Assert.Equal(HttpStatusCode.OK, unassigned.StatusCode);

        using var scopedRoleDetail = await global.GetAsync($"/api/v1/roles/{scopedRole.Id}", token);
        using var delegateIdentity = await MutateAsync(global, HttpMethod.Put, $"/api/v1/roles/{scopedRole.Id}/permissions",
            new ReplaceRolePermissionsRequest([new("identity.manage", "All"), new("finance.view", "All")]),
            scopedRoleDetail.Headers.ETag?.Tag, null, token);
        Assert.Equal(HttpStatusCode.OK, delegateIdentity.StatusCode);
        using var previousPermissionSession = await scoped.GetAsync("/api/v1/auth/me", token);
        Assert.Equal(HttpStatusCode.Unauthorized, previousPermissionSession.StatusCode);
        await LoginAsync(scoped, scopedName, password, token);
        using var ownDepartmentOptions = await scoped.GetAsync("/api/v1/departments?options=true", token);
        var options = Assert.IsType<AdministrationPageResponse>(
            await ownDepartmentOptions.Content.ReadFromJsonAsync<AdministrationPageResponse>(token));
        Assert.Equal(department.Id, Assert.Single(options.Items).Id);
        using var emptyRole = await MutateAsync(scoped, HttpMethod.Post, "/api/v1/roles",
            new RoleRequest("Delegated-" + suffix), null, Guid.NewGuid(), token);
        Assert.Equal(HttpStatusCode.Created, emptyRole.StatusCode);
        var delegated = Assert.IsType<AdministrationDetailResponse>(
            await emptyRole.Content.ReadFromJsonAsync<AdministrationDetailResponse>(token));
        using var escalated = await MutateAsync(scoped, HttpMethod.Put, $"/api/v1/roles/{delegated.Id}/permissions",
            new ReplaceRolePermissionsRequest([new("finance.view", "Department")]), emptyRole.Headers.ETag?.Tag, null, token);
        Assert.Equal(HttpStatusCode.Forbidden, escalated.StatusCode);

        using var linkedUser = await global.GetAsync($"/api/v1/users/{scopedUser.Id}", token);
        Assert.Equal(HttpStatusCode.OK, linkedUser.StatusCode);
        using var roleReplacement = await MutateAsync(global, HttpMethod.Post, $"/api/v1/users/{scopedUser.Id}/roles",
            new ReplaceUserRolesRequest([role.Id]), linkedUser.Headers.ETag?.Tag, Guid.NewGuid(), token);
        Assert.Equal(HttpStatusCode.OK, roleReplacement.StatusCode);
        using var revoked = await scoped.GetAsync("/api/v1/auth/me", token);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

        await db.Users.Where(user => user.Id != globalUser.Id && user.IsActive)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsActive, false), token);
        using var adminDetail = await global.GetAsync($"/api/v1/users/{globalUser.Id}", token);
        Assert.Equal(HttpStatusCode.OK, adminDetail.StatusCode);
        using var lastAdmin = await MutateAsync(global, HttpMethod.Post, $"/api/v1/users/{globalUser.Id}/roles",
            new ReplaceUserRolesRequest([]), adminDetail.Headers.ETag?.Tag, Guid.NewGuid(), token);
        Assert.Equal(HttpStatusCode.Conflict, lastAdmin.StatusCode);
        Assert.Contains("LAST_ACTIVE_ADMINISTRATOR", await lastAdmin.Content.ReadAsStringAsync(token));
        using var activeAdmin = await global.GetAsync("/api/v1/users", token);
        Assert.Equal(HttpStatusCode.OK, activeAdmin.StatusCode);

        var audit = Assert.IsType<AuditLogPageResponse>(await global.GetFromJsonAsync<AuditLogPageResponse>(
            "/api/v1/audit-logs?search=user.create", token));
        var createLog = Assert.Single(audit.Items, log => log.ResourceId == added.Id);
        Assert.DoesNotContain(password, createLog.AfterJson ?? "");
        Assert.Contains("user.create", createLog.Action);
        await transaction.RollbackAsync(token);
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private static async Task<HttpResponseMessage> ReplaceAsync(
        HttpClient client, Guid departmentId, string? tag, Guid[] managers, CancellationToken token)
    {
        var xsrf = await GetXsrfAsync(client, token);
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/departments/{departmentId}/managers")
        {
            Content = JsonContent.Create(new ReplaceDepartmentManagersRequest(managers))
        };
        request.Headers.Add("X-XSRF-TOKEN", xsrf);
        if (tag is not null)
        {
            request.Headers.Add("If-Match", tag);
        }

        return await client.SendAsync(request, token);
    }

    private static async Task LoginAsync(HttpClient client, string name, string password, CancellationToken token)
    {
        var xsrf = await GetXsrfAsync(client, token);
        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(name, password))
        };
        login.Headers.Add("X-XSRF-TOKEN", xsrf);
        using var response = await client.SendAsync(login, token);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> MutateAsync(HttpClient client, HttpMethod method, string path, object payload,
        string? tag, Guid? key, CancellationToken token)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(payload) };
        request.Headers.Add("X-XSRF-TOKEN", await GetXsrfAsync(client, token));
        if (tag is not null)
        {
            request.Headers.Add("If-Match", tag);
        }

        if (key is { } id)
        {
            request.Headers.Add("Idempotency-Key", id.ToString("D"));
        }

        return await client.SendAsync(request, token);
    }

    private static async Task<string> GetXsrfAsync(HttpClient client, CancellationToken token)
    {
        using var csrf = await client.GetAsync("/api/v1/auth/csrf", token);
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        var cookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie").Select(value => SetCookieHeaderValue.Parse(value)),
            item => item.Name == "XSRF-TOKEN");
        return Assert.IsType<string>(cookie.Value.Value);
    }
}
