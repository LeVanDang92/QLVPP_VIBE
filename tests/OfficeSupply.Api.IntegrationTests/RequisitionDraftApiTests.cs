using System.Globalization;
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
using OfficeSupply.Application.DocumentNumbering;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Numbering;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed partial class RequisitionDraftApiTests
{
    private const string Route = "/api/v1/requisitions";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Draft_RealSqlMergeReplayVersionAndUnitSnapshot_AreConsistent()
    {
        var failAfterNumber = false;
        using var original = CreateHost();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddScoped<IDocumentNumberGenerator>(sp => new FailingNumberGenerator(
                new SqlDocumentNumberGenerator(sp.GetRequiredService<OfficeSupplyDbContext>(), sp.GetRequiredService<TimeProvider>()),
                () => failAfterNumber))));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var now = TimeProvider.System.GetUtcNow();
        var code = "RQ-" + Guid.NewGuid().ToString("N");
        var password = Guid.NewGuid().ToString("N");
        var department = new Department(code, "Phòng thử yêu cầu", now, null);
        var otherDepartment = new Department(code + "-B", "Phòng khác", now, null);
        var person = new Employee(code, "Người tạo", code + "@example.test", department, now, null);
        var manager = new Employee(code + "-M", "Trưởng phòng", code + "-mgr@example.test", department, now, null);
        var transfer = new Employee(code + "-T", "Phòng mới", code + "-transfer@example.test", otherDepartment, now, null);
        var owner = NewUser("owner", person.Id);
        var colleague = NewUser("manager", manager.Id);
        var warehouse = NewUser("warehouse", null);
        var admin = NewUser("admin", null);
        var period = await FindPeriodAsync(db);
        var periodKey = period.ToString("yyyyMM", CultureInfo.InvariantCulture);
        var cycle = new OrderCycle(period.ToString("yyyy-MM", CultureInfo.InvariantCulture), now.AddHours(2), now, owner.Id);
        OrderCycle? raceCycle = null;
        string? racePeriod = null;
        cycle.Open(now, owner.Id);
        var category = new Category(code, "Mẫu", now, owner.Id);
        var oldUnit = new UnitOfMeasure(code, "Hộp", now, owner.Id);
        var newUnit = new UnitOfMeasure(code + "-NEW", "Cái", now, owner.Id);
        var first = new Product(new(code, "Bút", category.Id, oldUnit.Id, null, 0), now, owner.Id);
        var second = new Product(new(code + "-SECOND", "Giấy", category.Id, oldUnit.Id, null, 0), now, owner.Id);
        using var client = Client(factory);
        using var colleagueClient = Client(factory);
        using var warehouseClient = Client(factory);
        using var adminClient = Client(factory);
        try
        {
            db.AddRange(department, otherDepartment, person, manager, transfer, cycle, category, oldUnit, newUnit, first, second);
            await db.SaveChangesAsync(Token);
            foreach (var (account, role) in new[] { (owner, "DepartmentStaff"), (colleague, "DepartmentManager"),
                         (warehouse, "WarehouseStaff"), (admin, "SystemAdmin") })
            {
                Assert.True((await users.CreateAsync(account, password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(account, role)).Succeeded);
            }

            using (var anonymous = await client.GetAsync(Route, Token)) Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            foreach (var (agent, account) in new[] { (client, owner), (colleagueClient, colleague), (warehouseClient, warehouse), (adminClient, admin) })
            {
                using var loggedIn = await SendAsync(agent, HttpMethod.Post, "/api/v1/auth/login", new LoginRequest(account.UserName ?? "", password));
                Assert.Equal(HttpStatusCode.NoContent, loggedIn.StatusCode);
            }

            var lines = new RequisitionLineRequest?[] { new(first.Id, "2.500", "Z"), new(first.Id, "3.25", "A"), new(second.Id, "1", null) };
            var body = new CreateRequisitionRequest(cycle.Id, department.Id, " fixture ", lines);
            using (var missingCsrf = await client.PostAsJsonAsync(Route, body, Token))
                await ProblemAsync(missingCsrf, HttpStatusCode.BadRequest, "CSRF_INVALID");
            using (var denied = await SendAsync(adminClient, HttpMethod.Post, Route, body, key: Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using (var spoofed = await SendAsync(client, HttpMethod.Post, Route, body with { DepartmentId = otherDepartment.Id }, key: Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.NotFound, spoofed.StatusCode);
            using (var invalid = await SendAsync(client, HttpMethod.Post, Route, body with { Items = [new(first.Id, "0.0001", null)] }, key: Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

            failAfterNumber = true;
            await using (var failureScope = factory.Services.CreateAsyncScope())
            {
                var store = failureScope.ServiceProvider.GetRequiredService<IRequisitionStore>();
                await Assert.ThrowsAsync<InvalidOperationException>(() => store.WriteAsync(new(owner.Id, "failed-number-fixture", null,
                    cycle.Id, department.Id, Guid.NewGuid(), null, null, [new(first.Id, Guid.Empty, 1, null)]), Token));
            }
            Assert.False(await db.Set<DocumentCounter>().AnyAsync(row => row.DocumentType == "REQ" && row.Period == periodKey, Token));
            failAfterNumber = false;

            var key = Guid.NewGuid();
            using var created = await SendAsync(client, HttpMethod.Post, Route, body, key: key);
            var draft = await ReadAsync(created, HttpStatusCode.Created);
            Assert.Equal($"REQ-{periodKey}-000001", draft.Number);
            Assert.Equal($"{Route}/{draft.Id}", created.Headers.Location?.AbsolutePath);
            Assert.Equal(owner.Id, draft.RequestedBy);
            Assert.Null(draft.SubmittedAt);
            Assert.Null(draft.AssignedApproverId);
            var originalLine = Assert.Single(draft.Items, line => line.ProductId == first.Id);
            Assert.Equal("5.750", originalLine.Quantity);
            Assert.Equal("A\nZ", originalLine.Reason);
            using var replay = await SendAsync(client, HttpMethod.Post, Route, body with { Items = lines.Reverse().ToArray() }, key: key);
            Assert.Equal(draft.Number, (await ReadAsync(replay, HttpStatusCode.Created)).Number);
            using var duplicate = await SendAsync(colleagueClient, HttpMethod.Post, Route, body, key: Guid.NewGuid());
            await ProblemAsync(duplicate, HttpStatusCode.Conflict, "ACTIVE_REQUISITION_EXISTS");
            Assert.Equal(1, await db.Set<DocumentCounter>().Where(row => row.DocumentType == "REQ" && row.Period == periodKey)
                .Select(row => row.LastNumber).SingleAsync(Token));

            var path = $"{Route}/{draft.Id}";
            using (var canRead = await colleagueClient.GetAsync(path, Token)) Assert.Equal(HttpStatusCode.OK, canRead.StatusCode);
            using (var assigned = await warehouseClient.GetAsync(path, Token)) Assert.Equal(HttpStatusCode.NotFound, assigned.StatusCode);
            var mine = Assert.IsType<RequisitionPageResponse>(await colleagueClient.GetFromJsonAsync<RequisitionPageResponse>($"{Route}?mine=true&cycleId={cycle.Id}", Token));
            Assert.Empty(mine.Items);

            var replacement = new UpdateRequisitionRequest(draft.Notes, [new(first.Id, "6", "A\nZ"), new(second.Id, "1", null)]);
            using (var forbidden = await SendAsync(colleagueClient, HttpMethod.Put, path, replacement, draft.Version))
                Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
            using var updated = await SendAsync(client, HttpMethod.Put, path, replacement, draft.Version);
            var next = await ReadAsync(updated, HttpStatusCode.OK);
            Assert.NotEqual(draft.Version, next.Version);
            Assert.Equal(originalLine.Id, Assert.Single(next.Items, line => line.ProductId == first.Id).Id);
            using var stale = await SendAsync(client, HttpMethod.Put, path, replacement, draft.Version);
            await ProblemAsync(stale, HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");

            first.Update(new(first.Code, first.Name, category.Id, newUnit.Id, null, 0), now, owner.Id);
            await db.SaveChangesAsync(Token);
            var locked = Assert.IsType<RequisitionResponse>(await client.GetFromJsonAsync<RequisitionResponse>(path, Token));
            var retained = Assert.Single(locked.Items, item => item.ProductId == first.Id);
            Assert.Equal(oldUnit.Id, retained.UnitOfMeasureId);
            Assert.False(retained.CanChangeLine);
            using var wrongUnit = await SendAsync(client, HttpMethod.Put, path, replacement with { Items = [new(first.Id, "7", "A\nZ"), new(second.Id, "1", null)] }, locked.Version);
            Assert.Equal(HttpStatusCode.BadRequest, wrongUnit.StatusCode);
            using var removed = await SendAsync(client, HttpMethod.Put, path, replacement with { Items = [new(second.Id, "1", null)] }, locked.Version);
            var withoutOld = await ReadAsync(removed, HttpStatusCode.OK);
            using var added = await SendAsync(client, HttpMethod.Put, path, replacement, withoutOld.Version);
            var restored = await ReadAsync(added, HttpStatusCode.OK);
            var addedLine = Assert.Single(restored.Items, item => item.ProductId == first.Id);
            Assert.Equal(newUnit.Id, addedLine.UnitOfMeasureId);
            Assert.NotEqual(originalLine.Id, addedLine.Id);

            var competing = await Task.WhenAll(
                SendAsync(client, HttpMethod.Put, path, replacement with { Items = [new(first.Id, "8", "A\nZ"), new(second.Id, "1", null)] }, restored.Version),
                SendAsync(client, HttpMethod.Put, path, replacement with { Items = [new(first.Id, "9", "A\nZ"), new(second.Id, "1", null)] }, restored.Version));
            Assert.Single(competing, item => item.StatusCode == HttpStatusCode.OK);
            Assert.Single(competing, item => item.StatusCode == HttpStatusCode.PreconditionFailed);
            foreach (var result in competing) result.Dispose();
            restored = Assert.IsType<RequisitionResponse>(await client.GetFromJsonAsync<RequisitionResponse>(path, Token));
            Assert.Contains(Assert.Single(restored.Items, item => item.ProductId == first.Id).Quantity, new[] { "8.000", "9.000" });

            var newPeriod = await FindPeriodAsync(db);
            racePeriod = newPeriod.ToString("yyyyMM", CultureInfo.InvariantCulture);
            raceCycle = new OrderCycle(newPeriod.ToString("yyyy-MM", CultureInfo.InvariantCulture), now.AddHours(2), now, owner.Id);
            raceCycle.Open(now, owner.Id);
            db.OrderCycles.Add(raceCycle);
            await db.SaveChangesAsync(Token);
            var racingBody = body with { CycleId = raceCycle.Id };
            var racingCreates = await Task.WhenAll(SendAsync(client, HttpMethod.Post, Route, racingBody, key: Guid.NewGuid()),
                SendAsync(colleagueClient, HttpMethod.Post, Route, racingBody, key: Guid.NewGuid()));
            Assert.Single(racingCreates, item => item.StatusCode == HttpStatusCode.Created);
            await ProblemAsync(Assert.Single(racingCreates, item => item.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict,
                "ACTIVE_REQUISITION_EXISTS");
            foreach (var result in racingCreates) result.Dispose();
            Assert.Equal(1, await db.Set<DocumentCounter>().Where(row => row.DocumentType == "REQ" && row.Period == racePeriod)
                .Select(row => row.LastNumber).SingleAsync(Token));

            await db.Database.ExecuteSqlAsync($"""
                UPDATE [procurement].[OrderCycles] SET DeadlineAt = {now.AddMinutes(-1)} WHERE Id = {cycle.Id};
                """, Token);
            using (var expired = await SendAsync(client, HttpMethod.Put, path, replacement, restored.Version))
                await ProblemAsync(expired, HttpStatusCode.Conflict, "DEADLINE_EXCEEDED");
            await db.Database.ExecuteSqlAsync($"""
                UPDATE [procurement].[OrderCycles] SET Status = N'Closed' WHERE Id = {cycle.Id};
                """, Token);
            using (var closed = await SendAsync(client, HttpMethod.Put, path, replacement, restored.Version))
                await ProblemAsync(closed, HttpStatusCode.Conflict, "INVALID_STATE");

            await db.Database.ExecuteSqlAsync($"""
                UPDATE [procurement].[OrderCycles] SET Status = N'Open', DeadlineAt = {now.AddHours(2)} WHERE Id = {cycle.Id};
                UPDATE [procurement].[Requisitions] SET Status = N'Returned' WHERE Id = {draft.Id};
                """, Token);
            restored = Assert.IsType<RequisitionResponse>(await client.GetFromJsonAsync<RequisitionResponse>(path, Token));
            using (var returned = await SendAsync(client, HttpMethod.Put, path, replacement, restored.Version))
                await ProblemAsync(returned, HttpStatusCode.Conflict, "INVALID_STATE");
            Assert.Equal(1, await db.AuditLogs.CountAsync(log => log.ResourceId == draft.Id && log.Action == "requisition.create", Token));
            Assert.Equal(4, await db.AuditLogs.CountAsync(log => log.ResourceId == draft.Id && log.Action == "requisition.update", Token));

            owner.EmployeeId = transfer.Id;
            Assert.True((await users.UpdateAsync(owner)).Succeeded);
            using var previousRead = await client.GetAsync(path, Token);
            Assert.Equal(HttpStatusCode.OK, previousRead.StatusCode);
            using var previousEdit = await SendAsync(client, HttpMethod.Put, path, replacement, restored.Version);
            Assert.Equal(HttpStatusCode.NotFound, previousEdit.StatusCode);
            using var previousReplay = await SendAsync(client, HttpMethod.Post, Route, body, key: key);
            Assert.Equal(HttpStatusCode.NotFound, previousReplay.StatusCode);
            Assert.False(await db.Set<OfficeSupply.Persistence.Outbox.OutboxMessage>().AnyAsync(row => row.CreatedBy == owner.Id || row.CreatedBy == colleague.Id, Token));
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE i FROM [procurement].[RequisitionItems] i JOIN [procurement].[Requisitions] r ON i.RequisitionId=r.Id WHERE r.CycleId IN ({cycle.Id},{raceCycle?.Id});
                DELETE FROM [procurement].[Requisitions] WHERE CycleId IN ({cycle.Id},{raceCycle?.Id});
                DELETE FROM [procurement].[OrderCycles] WHERE Id IN ({cycle.Id},{raceCycle?.Id});
                DELETE FROM [system].[DocumentCounters] WHERE DocumentType=N'REQ' AND Period IN ({periodKey},{racePeriod});
                DELETE FROM [system].[AuditLogs] WHERE ActorId IN ({owner.Id},{colleague.Id},{warehouse.Id},{admin.Id});
                DELETE FROM [system].[IdempotencyRecords] WHERE UserId IN ({owner.Id},{colleague.Id},{warehouse.Id},{admin.Id});
                DELETE FROM [identity].[UserSessions] WHERE UserId IN ({owner.Id},{colleague.Id},{warehouse.Id},{admin.Id});
                DELETE FROM [identity].[Users] WHERE Id IN ({owner.Id},{colleague.Id},{warehouse.Id},{admin.Id});
                DELETE FROM [catalog].[Products] WHERE Id IN ({first.Id},{second.Id});
                DELETE FROM [catalog].[Categories] WHERE Id={category.Id};
                DELETE FROM [catalog].[UnitsOfMeasure] WHERE Id IN ({oldUnit.Id},{newUnit.Id});
                DELETE FROM [organization].[Employees] WHERE Id IN ({person.Id},{manager.Id},{transfer.Id});
                DELETE FROM [organization].[Departments] WHERE Id IN ({department.Id},{otherDepartment.Id});
                COMMIT;
                """, CancellationToken.None);
        }

        ApplicationUser NewUser(string suffix, Guid? employeeId) => new()
        {
            UserName = code + suffix,
            Email = code + suffix + "@example.test",
            EmployeeId = employeeId,
            CreatedAt = now,
            MustChangePassword = false
        };
    }

    private static WebApplicationFactory<Program> CreateHost()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires VPP_VIBE_TEST_DB.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(connection).InitialCatalog);
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connection })));
    }

    private static async Task<DateOnly> FindPeriodAsync(OfficeSupplyDbContext db)
    {
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var cycles = (await db.OrderCycles.Select(row => row.Code).ToArrayAsync(Token)).ToHashSet(StringComparer.Ordinal);
        var counters = (await db.Set<DocumentCounter>().Where(row => row.DocumentType == "REQ").Select(row => row.Period).ToArrayAsync(Token)).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(3200, 3000).Select(year => new DateOnly(year, 11, 1)).First(date =>
            !cycles.Contains(date.ToString("yyyy-MM", CultureInfo.InvariantCulture)) && !counters.Contains(date.ToString("yyyyMM", CultureInfo.InvariantCulture)));
    }

    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body, string? version = null, Guid? key = null)
    {
        using var csrf = await client.GetAsync("/api/v1/auth/csrf", Token);
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        var cookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie").Select(value => SetCookieHeaderValue.Parse(value)), item => item.Name == "XSRF-TOKEN");
        using var message = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        message.Headers.Add("X-XSRF-TOKEN", cookie.Value.Value);
        if (key.HasValue) message.Headers.Add("Idempotency-Key", key.Value.ToString("D"));
        if (version is not null) message.Headers.Add("If-Match", $"\"{version}\"");
        return await client.SendAsync(message, Token);
    }

    private static async Task<RequisitionResponse> ReadAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        var value = Assert.IsType<RequisitionResponse>(await response.Content.ReadFromJsonAsync<RequisitionResponse>(Token));
        Assert.Equal($"\"{value.Version}\"", response.Headers.ETag?.Tag);
        return value;
    }

    private static async Task ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    private sealed class FailingNumberGenerator(IDocumentNumberGenerator inner, Func<bool> fail) : IDocumentNumberGenerator
    {
        public async Task<string> GenerateAsync(DocumentType documentType, DateOnly period, Guid? actorId, CancellationToken cancellationToken)
        {
            var number = await inner.GenerateAsync(documentType, period, actorId, cancellationToken);
            return fail() ? throw new InvalidOperationException("Fixture failure after number allocation.") : number;
        }
    }
}
