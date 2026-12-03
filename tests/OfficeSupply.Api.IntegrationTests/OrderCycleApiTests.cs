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
using OfficeSupply.Application.Features.OrderCycles;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Outbox;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class OrderCycleApiTests
{
    private const string Route = "/api/v1/order-cycles";
    private static readonly DateTimeOffset Deadline = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero).AddTicks(1234567);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Write_ApprovedLifecycle_EnforcesAuthorizationVersionReplayAndOutbox()
    {
        var duplicateOutbox = false;
        using var originalFactory = CreateHost();
        using var factory = originalFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddScoped<IOutboxWriter>(sp => new RepeatOutboxWriter(
                new SqlOutboxWriter(sp.GetRequiredService<OfficeSupplyDbContext>(), sp.GetRequiredService<TimeProvider>()),
                () => duplicateOutbox))));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = GetDb(scope.ServiceProvider);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var prefix = "CY-" + Guid.NewGuid().ToString("N");
        var password = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var department = new Department(prefix, "Cycle test", now, null);
        var employee = new Employee(prefix, "Cycle recipient", prefix + "@example.test", department, now, null);
        var purchaser = NewUser("purchaser");
        var recipient = NewUser("recipient", employee.Id);
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var viewer = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var code = await UnusedCodeAsync(db);
        var nextCode = code[..^2] + "12";
        var obsolete = now.AddDays(-1).ToString("O");
        var future = now.AddDays(2).ToString("O");
        var reopenedDeadline = now.AddDays(3).ToString("O");
        var later = now.AddDays(4).ToString("O");
        var createKey = Guid.NewGuid();
        Guid? cycleId = null;
        try
        {
            db.Departments.Add(department);
            db.Employees.Add(employee);
            await db.SaveChangesAsync(Token);
            Assert.True((await users.CreateAsync(purchaser, password)).Succeeded);
            Assert.True((await users.CreateAsync(recipient, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(purchaser, "PurchasingStaff")).Succeeded);
            Assert.True((await users.AddToRoleAsync(recipient, "DepartmentStaff")).Succeeded);
            await LoginAsync(client, purchaser, password);
            await LoginAsync(viewer, recipient, password);

            var createBody = new OrderCycleRequest(code, obsolete);
            using var denied = await SendAsync(viewer, HttpMethod.Post, Route, createBody, key: Guid.NewGuid());
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var noCsrf = await client.PostAsJsonAsync(Route, createBody, Token);
            await AssertProblemAsync(noCsrf, HttpStatusCode.BadRequest, "CSRF_INVALID");
            using var created = await SendAsync(client, HttpMethod.Post, Route, createBody, key: createKey);
            var draft = await ReadCycleAsync(created, HttpStatusCode.Created);
            cycleId = draft.Id;
            var path = $"{Route}/{draft.Id}";
            Assert.EndsWith(path, created.Headers.Location?.ToString());
            using var replay = await SendAsync(client, HttpMethod.Post, Route, createBody, key: createKey);
            Assert.Equal(draft, await ReadCycleAsync(replay, HttpStatusCode.Created));
            using var conflict = await SendAsync(client, HttpMethod.Post, Route, createBody with { DeadlineAt = future }, key: createKey);
            await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "IDEMPOTENCY_CONFLICT");
            using var duplicate = await SendAsync(client, HttpMethod.Post, Route, createBody, key: Guid.NewGuid());
            await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "DUPLICATE_VALUE");

            using var expired = await ActAsync("open", new { }, draft, Guid.NewGuid());
            await AssertProblemAsync(expired, HttpStatusCode.Conflict, "DEADLINE_EXCEEDED");
            using var missingVersion = await SendAsync(client, HttpMethod.Put, path, new OrderCycleRequest(nextCode, future));
            Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
            using var updated = await SendAsync(client, HttpMethod.Put, path, new OrderCycleRequest(nextCode, future), draft.Version);
            draft = await ReadCycleAsync(updated, HttpStatusCode.OK);
            Assert.Equal(nextCode, draft.Code);

            var openKey = Guid.NewGuid();
            using var opened = await ActAsync("open", new { }, draft, openKey);
            var active = await ReadCycleAsync(opened, HttpStatusCode.OK);
            Assert.Equal("Open", active.Status);
            using var openReplay = await ActAsync("open", new { }, draft, openKey);
            Assert.Equal(active, await ReadCycleAsync(openReplay, HttpStatusCode.OK));
            using var stale = await ActAsync("close", new { }, draft, Guid.NewGuid());
            await AssertProblemAsync(stale, HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");

            using var closed = await ActAsync("close", new { reason = "  Đóng sớm  " }, active, Guid.NewGuid());
            var closedCycle = await ReadCycleAsync(closed, HttpStatusCode.OK);
            Assert.Equal("Closed", closedCycle.Status);
            using var lateReplay = await ActAsync("open", new { }, draft, openKey);
            Assert.Equal(active, await ReadCycleAsync(lateReplay, HttpStatusCode.OK));
            Assert.Equal("Closed", (await client.GetFromJsonAsync<OrderCycleResponse>(path, Token))?.Status);

            using var blank = await ActAsync("reopen", new { deadlineAt = reopenedDeadline, reason = "  " }, closedCycle, Guid.NewGuid());
            Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
            using var reopened = await ActAsync("reopen", new { deadlineAt = reopenedDeadline, reason = "  Mở lại  " }, closedCycle, Guid.NewGuid());
            active = await ReadCycleAsync(reopened, HttpStatusCode.OK);
            Assert.Equal("Mở lại", active.ReopenedReason);
            Assert.Equal(draft.Id, active.Id);
            using var shorten = await ActAsync("extend-deadline", new { deadlineAt = future, reason = "Shorten" }, active, Guid.NewGuid());
            await AssertProblemAsync(shorten, HttpStatusCode.Conflict, "DEADLINE_NOT_EXTENDED");
            var contenders = await Task.WhenAll(
                ActAsync("extend-deadline", new { deadlineAt = later, reason = "Gia hạn A" }, active, Guid.NewGuid()),
                ActAsync("extend-deadline", new { deadlineAt = now.AddDays(5).ToString("O"), reason = "Gia hạn B" }, active, Guid.NewGuid()));
            foreach (var response in contenders) response.Dispose();
            Assert.Single(contenders, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(contenders, response => response.StatusCode == HttpStatusCode.PreconditionFailed);

            var audit = await db.AuditLogs.AsNoTracking().Where(row => row.ResourceId == draft.Id).ToArrayAsync(Token);
            Assert.Equal(6, audit.Length);
            Assert.Equal("Đóng sớm", Assert.Single(audit, row => row.Action == "order-cycle.close").Reason);
            var messages = await db.Set<OutboxMessage>().AsNoTracking()
                .Where(message => message.CreatedBy == purchaser.Id).ToArrayAsync(Token);
            var received = messages.Where(message => message.EventKey.EndsWith(recipient.Id.ToString("N"), StringComparison.Ordinal)).ToArray();
            Assert.Equal(new[] { "order-cycle.deadline-extended", "order-cycle.opened", "order-cycle.reopened" },
                received.Select(message => message.Type).Order(StringComparer.Ordinal));
            Assert.DoesNotContain(messages, message => message.EventKey.EndsWith(purchaser.Id.ToString("N"), StringComparison.Ordinal));
            foreach (var message in received)
            {
                using var payload = JsonDocument.Parse(message.Payload);
                var occurrence = payload.RootElement.GetProperty("occurrenceId").GetGuid();
                Assert.Contains(audit, row => row.Id == occurrence);
                Assert.Equal(nextCode, payload.RootElement.GetProperty("data").GetProperty("code").GetString());
                Assert.Equal(OutboxStatus.Pending, message.Status);
            }

            var current = Assert.IsType<OrderCycleResponse>(await client.GetFromJsonAsync<OrderCycleResponse>(path, Token));
            var failingKey = Guid.NewGuid();
            duplicateOutbox = true;
            await using (var failureScope = factory.Services.CreateAsyncScope())
            {
                var store = failureScope.ServiceProvider.GetRequiredService<IOrderCycleStore>();
                var failure = await Assert.ThrowsAsync<DbUpdateException>(() => store.WriteAsync(new(
                    OrderCycleAction.ExtendDeadline, purchaser.Id, "cycle-outbox-rollback", current.Id, failingKey,
                    Convert.FromBase64String(current.Version), null, now.AddDays(6), "Rollback fixture"), Token));
                Assert.Equal(2601, Assert.IsType<SqlException>(failure.InnerException).Number);
            }
            Assert.Equal(current, await client.GetFromJsonAsync<OrderCycleResponse>(path, Token));
            Assert.Equal(audit.Length, await db.AuditLogs.CountAsync(row => row.ResourceId == draft.Id, Token));
            Assert.Equal(messages.Length, await db.Set<OutboxMessage>().CountAsync(row => row.CreatedBy == purchaser.Id, Token));
            Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == purchaser.Id && row.Key == failingKey.ToString("D"), Token));

            Task<HttpResponseMessage> ActAsync(string action, object body, OrderCycleResponse cycle, Guid key) =>
                SendAsync(client, HttpMethod.Post, $"{path}/{action}", body, cycle.Version, key);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM [notification].[OutboxMessages] WHERE [CreatedBy] = {purchaser.Id}", CancellationToken.None);
            await db.Database.ExecuteSqlAsync($"DELETE FROM [system].[IdempotencyRecords] WHERE [UserId] = {purchaser.Id}", CancellationToken.None);
            if (cycleId is { } id)
                await db.Database.ExecuteSqlAsync($"DELETE FROM [procurement].[OrderCycles] WHERE [Id] = {id}", CancellationToken.None);
            foreach (var user in new[] { purchaser, recipient })
            {
                await db.Database.ExecuteSqlAsync($"DELETE FROM [identity].[UserSessions] WHERE [UserId] = {user.Id}", CancellationToken.None);
                await db.Database.ExecuteSqlAsync($"DELETE FROM [system].[AuditLogs] WHERE [ActorId] = {user.Id}", CancellationToken.None);
                if (await users.FindByIdAsync(user.Id.ToString()) is { } saved)
                    Assert.True((await users.DeleteAsync(saved)).Succeeded);
            }
            await db.Database.ExecuteSqlAsync($"DELETE FROM [organization].[Employees] WHERE [Id] = {employee.Id}", CancellationToken.None);
            await db.Database.ExecuteSqlAsync($"DELETE FROM [organization].[Departments] WHERE [Id] = {department.Id}", CancellationToken.None);
        }

        ApplicationUser NewUser(string suffix, Guid? employeeId = null) => new()
        {
            UserName = prefix + suffix,
            Email = prefix + suffix + "@example.test",
            CreatedAt = now,
            MustChangePassword = false,
            EmployeeId = employeeId
        };
    }

    [Fact]
    public async Task Read_CycleViewAll_UsesPagingVersionAndPermission()
    {
        using var factory = CreateHost();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = GetDb(scope.ServiceProvider);
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var first = new OrderCycle(await UnusedCodeAsync(db), Deadline, Deadline.AddDays(-1), Guid.NewGuid());
        var prefix = $"CYCLE-{Guid.NewGuid():N}";
        var reader = new ApplicationUser
        {
            UserName = prefix + "-reader",
            Email = prefix + "-reader@example.test",
            CreatedAt = DateTimeOffset.UtcNow,
            MustChangePassword = false
        };
        var admin = new ApplicationUser
        {
            UserName = prefix + "-admin",
            Email = prefix + "-admin@example.test",
            CreatedAt = DateTimeOffset.UtcNow,
            MustChangePassword = false
        };
        var password = Guid.NewGuid().ToString("N");
        using var viewer = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var system = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        try
        {
            db.OrderCycles.Add(first);
            await db.SaveChangesAsync(Token);
            Assert.True((await manager.CreateAsync(reader, password)).Succeeded);
            Assert.True((await manager.CreateAsync(admin, password)).Succeeded);
            Assert.True((await manager.AddToRoleAsync(reader, "DepartmentStaff")).Succeeded);
            Assert.True((await manager.AddToRoleAsync(admin, "SystemAdmin")).Succeeded);
            await ExpectGetAsync(viewer, Route, HttpStatusCode.Unauthorized);
            await LoginAsync(viewer, reader, password);
            await LoginAsync(system, admin, password);
            await ExpectGetAsync(system, Route, HttpStatusCode.Forbidden);
            await ExpectGetAsync(viewer, $"{Route}/{Guid.NewGuid()}", HttpStatusCode.NotFound);
            await ExpectGetAsync(viewer, $"{Route}?pageSize=101", HttpStatusCode.BadRequest);
            await ExpectGetAsync(viewer, $"{Route}?status=Expired", HttpStatusCode.BadRequest);
            await ExpectGetAsync(viewer, $"{Route}?sort=other", HttpStatusCode.BadRequest);

            var page = Assert.IsType<OrderCyclePageResponse>(await viewer.GetFromJsonAsync<OrderCyclePageResponse>(
                $"{Route}?search={first.Code}&status=Draft&sort=-deadlineAt", Token));
            Assert.Equal(25, page.PageSize);
            Assert.Equal(1, page.TotalCount);
            var cycle = Assert.Single(page.Items);
            Assert.Equal(Deadline, cycle.DeadlineAt);
            Assert.Equal(TimeSpan.Zero, cycle.DeadlineAt.Offset);
            Assert.Equal("Draft", cycle.Status);
            Assert.Null(cycle.ReopenedReason);
            using var response = await viewer.GetAsync($"{Route}/{first.Id}", Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal($"\"{cycle.Version}\"", response.Headers.ETag?.Tag);
            Assert.Equal(cycle, await response.Content.ReadFromJsonAsync<OrderCycleResponse>(Token));
        }
        finally
        {
            await DeleteCycleAsync(db, first.Code);
            foreach (var user in new[] { reader, admin })
            {
                await db.Database.ExecuteSqlAsync($"DELETE FROM [identity].[UserSessions] WHERE [UserId] = {user.Id}", CancellationToken.None);
                await db.Database.ExecuteSqlAsync($"DELETE FROM [system].[AuditLogs] WHERE [ActorId] = {user.Id}", CancellationToken.None);
                if (await manager.FindByIdAsync(user.Id.ToString()) is { } saved)
                {
                    Assert.True((await manager.DeleteAsync(saved)).Succeeded);
                }
            }
        }
    }

    [Fact]
    public async Task Schema_ConcurrentSameMonth_PersistsExactlyOneCycle()
    {
        using var factory = CreateHost();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = GetDb(scope.ServiceProvider);
        var code = await UnusedCodeAsync(db);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var operations = Enumerable.Range(0, 8).Select(_ => InsertAsync()).ToArray();
            gate.SetResult();
            var results = await Task.WhenAll(operations);
            Assert.Equal(1, results.Count(item => item == 0));
            Assert.Equal(7, results.Count(item => item == 2601));
            var cycle = await db.OrderCycles.SingleAsync(row => row.Code == code, Token);
            Assert.Equal(8, Convert.FromBase64String(RowVersions.Encode(db, cycle)).Length);
            var invalid = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"""
                UPDATE [procurement].[OrderCycles] SET [Code] = N'2026-13' WHERE [Id] = {cycle.Id}
                """, Token));
            Assert.Equal(547, invalid.Number);
        }
        finally
        {
            await DeleteCycleAsync(db, code);
        }

        async Task<int> InsertAsync()
        {
            await gate.Task.WaitAsync(Token);
            await using var writer = factory.Services.CreateAsyncScope();
            var database = GetDb(writer.ServiceProvider);
            database.OrderCycles.Add(new OrderCycle(code, Deadline, Deadline.AddDays(-1), Guid.NewGuid()));
            try
            {
                await database.SaveChangesAsync(Token);
                return 0;
            }
            catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 })
            {
                return 2601;
            }
        }
    }

    [Fact]
    public async Task LockedRead_AfterCompetingClose_UsesCommittedStatusAndPreciseDeadline()
    {
        using var factory = CreateHost();
        await using var firstScope = factory.Services.CreateAsyncScope();
        var db = GetDb(firstScope.ServiceProvider);
        var cycle = new OrderCycle(await UnusedCodeAsync(db), Deadline, Deadline.AddDays(-1), Guid.NewGuid());
        db.OrderCycles.Add(cycle);
        await db.SaveChangesAsync(Token);
        db.ChangeTracker.Clear();
        try
        {
            await db.Database.ExecuteSqlAsync($"UPDATE [procurement].[OrderCycles] SET [Status] = N'Open' WHERE [Id] = {cycle.Id}", Token);
            await using var writer = await db.Database.BeginTransactionAsync(Token);
            var locked = await OrderCycleWriteLocks.ById(db, cycle.Id).SingleAsync(Token);
            Assert.True(locked.IsSubmissionWindowOpen(Deadline.AddTicks(-1)));
            Assert.False(locked.IsSubmissionWindowOpen(Deadline));
            Assert.False(locked.IsSubmissionWindowOpen(Deadline.AddTicks(1)));
            Assert.Equal(OrderCycleStatus.Open, locked.Status);
            var version = RowVersions.Encode(db, locked);
            locked.Close(Deadline, Guid.NewGuid());
            await db.SaveChangesAsync(Token);
            Assert.NotEqual(version, RowVersions.Encode(db, locked));

            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var contender = TryReadForSubmissionAsync();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            var timeout = Task.Delay(250, Token);
            var completed = await Task.WhenAny(contender, timeout);
            await writer.CommitAsync(Token);
            Assert.Same(timeout, completed);
            Assert.Equal(OrderCycleStatus.Closed, await contender);

            async Task<OrderCycleStatus> TryReadForSubmissionAsync()
            {
                await using var secondScope = factory.Services.CreateAsyncScope();
                var second = GetDb(secondScope.ServiceProvider);
                await using var transaction = await second.Database.BeginTransactionAsync(Token);
                ready.SetResult();
                return (await OrderCycleWriteLocks.ById(second, cycle.Id).SingleAsync(Token)).Status;
            }
        }
        finally
        {
            await DeleteCycleAsync(db, cycle.Code);
        }
    }

    private static WebApplicationFactory<Program> CreateHost()
    {
        var connection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connection), "Requires VPP_VIBE_TEST_DB.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(connection).InitialCatalog);
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connection })));
    }

    private static OfficeSupplyDbContext GetDb(IServiceProvider services)
    {
        var db = services.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        return db;
    }

    private static async Task<string> UnusedCodeAsync(OfficeSupplyDbContext db)
    {
        var taken = (await db.OrderCycles.Select(row => row.Code).ToArrayAsync(Token)).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(3000, 6000).Select(year => year.ToString(CultureInfo.InvariantCulture))
            .Where(year => !taken.Contains(year + "-11") && !taken.Contains(year + "-12"))
            .Select(year => year + "-11").First();
    }

    private static Task<int> DeleteCycleAsync(OfficeSupplyDbContext db, string code) => db.Database.ExecuteSqlAsync(
        $"DELETE FROM [procurement].[OrderCycles] WHERE [Code] = {code}", CancellationToken.None);

    private static async Task ExpectGetAsync(HttpClient client, string path, HttpStatusCode expected)
    {
        using var response = await client.GetAsync(path, Token);
        Assert.Equal(expected, response.StatusCode);
    }

    private static async Task LoginAsync(HttpClient client, ApplicationUser user, string password)
    {
        using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/auth/login", new LoginRequest(user.UserName ?? "", password));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path,
        object body, string? version = null, Guid? key = null)
    {
        using var csrf = await client.GetAsync("/api/v1/auth/csrf", Token);
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        var cookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie").Select(value => SetCookieHeaderValue.Parse(value)),
            item => item.Name == "XSRF-TOKEN");
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-XSRF-TOKEN", cookie.Value.Value);
        if (version is not null) request.Headers.Add("If-Match", $"\"{version}\"");
        if (key.HasValue) request.Headers.Add("Idempotency-Key", key.Value.ToString("D"));
        return await client.SendAsync(request, Token);
    }

    private static async Task<OrderCycleResponse> ReadCycleAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        var cycle = Assert.IsType<OrderCycleResponse>(await response.Content.ReadFromJsonAsync<OrderCycleResponse>(Token));
        Assert.Equal($"\"{cycle.Version}\"", response.Headers.ETag?.Tag);
        return cycle;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    private sealed class RepeatOutboxWriter(IOutboxWriter writer, Func<bool> duplicate) : IOutboxWriter
    {
        public void Stage<TData>(OutboxEvent message, TData data, CancellationToken cancellationToken) where TData : class
        {
            writer.Stage(message, data, cancellationToken);
            if (duplicate())
            {
                writer.Stage(message, data, cancellationToken);
            }
        }
    }
}
