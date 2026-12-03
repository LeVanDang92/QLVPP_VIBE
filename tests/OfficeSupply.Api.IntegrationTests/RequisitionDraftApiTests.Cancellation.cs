using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Numbering;
using OfficeSupply.Persistence.Outbox;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class RequisitionDraftApiTests
{
    [Fact]
    public async Task CancellationBoundary_RealSqlRejectsUnknownObjectsAndHiddenMetadata()
    {
        using var factory = CreateHost();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        Assert.True(await RequisitionCancellationBoundary.CanCancelAsync(db, Guid.Empty, Token));
        await db.Database.ExecuteSqlRawAsync("CREATE USER [S38MetadataProbe] WITHOUT LOGIN;", Token);
        await db.Database.ExecuteSqlRawAsync("EXECUTE AS USER = N'S38MetadataProbe';", Token);
        try
        {
            Assert.False(await RequisitionCancellationBoundary.CanCancelAsync(db, Guid.Empty, Token));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("REVERT;", CancellationToken.None);
        }
        await db.Database.ExecuteSqlRawAsync("CREATE VIEW [inventory].[S38BoundaryProbe] AS SELECT 1 AS [Probe];", Token);
        Assert.False(await RequisitionCancellationBoundary.CanCancelAsync(db, Guid.Empty, Token));
        await transaction.RollbackAsync(Token);
        Assert.True(await RequisitionCancellationBoundary.CanCancelAsync(db, Guid.Empty, Token));
    }

    [Fact]
    public async Task Cancellation_RealSqlPreservesHistoryReleasesSlotAndFailsClosed()
    {
        var fault = new CancellationReplayFailure();
        using var original = CreateHost();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<OfficeSupplyDbContext>(options => options.AddInterceptors(fault))));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var now = DateTimeOffset.UtcNow;
        var code = $"S38-{Guid.NewGuid():N}";
        var unexpectedMigration = "99991231000000_" + code;
        var password = Guid.NewGuid().ToString("N");
        var department = new Department(code, "Cancellation fixture", now, null);
        var person = new Employee(code, "Requester", code + "@example.test", department, now, null);
        var leader = new Employee(code + "-M", "Manager", code + "-m@example.test", department, now, null);
        var owner = NewUser("-Owner", person.Id);
        var manager = NewUser("-Manager", leader.Id);
        var admin = NewUser("-Admin", null);
        var purchasing = NewUser("-Purchasing", null);
        var role = new ApplicationRole { Name = code, CreatedAt = now };
        var category = new Category(code, "Cancellation catalog", now, owner.Id);
        var unit = new UnitOfMeasure(code, "Box", now, owner.Id);
        var product = new Product(new(code, "Pen", category.Id, unit.Id, null, 0), now, owner.Id);
        var cycles = new List<OrderCycle>();
        using var client = Client(factory);
        using var rival = Client(factory);
        using var managerClient = Client(factory);
        using var adminClient = Client(factory);
        using var purchasingClient = Client(factory);
        try
        {
            db.AddRange(department, person, leader, category, unit, product);
            await db.SaveChangesAsync(Token);
            Assert.True((await roles.CreateAsync(role)).Succeeded);
            foreach (var (account, profile) in new[] { (owner, "DepartmentStaff"), (manager, "DepartmentManager"),
                         (admin, "SystemAdmin"), (purchasing, "PurchasingStaff") })
            {
                Assert.True((await users.CreateAsync(account, password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(account, profile)).Succeeded);
            }
            await db.Database.ExecuteSqlAsync($"""
                INSERT [identity].[RolePermissions](RoleId,PermissionId,Scope)
                SELECT {role.Id},Id,N'Department' FROM [identity].[Permissions] WHERE [Key]=N'requisitions.approve';
                INSERT [identity].[UserRoles](UserId,RoleId) VALUES ({manager.Id},{role.Id});
                INSERT [organization].[DepartmentManagers](DepartmentId,UserId) VALUES ({department.Id},{manager.Id});
                """, Token);
            foreach (var (agent, account) in new[] { (client, owner), (rival, owner), (managerClient, manager),
                         (adminClient, admin), (purchasingClient, purchasing) })
            {
                using var login = await SendAsync(agent, HttpMethod.Post, "/api/v1/auth/login", new LoginRequest(account.UserName ?? "", password));
                Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            }

            Assert.True(await RequisitionCancellationBoundary.CanCancelAsync(db, Guid.Empty, Token));
            var open = await NewCycleAsync(closed: false);
            var create = new CreateRequisitionRequest(open.Id, department.Id, "Keep notes", [new(product.Id, "2.750", null)]);
            using var response = await SendAsync(client, HttpMethod.Post, Route, create, key: Guid.NewGuid());
            var originalDraft = await ReadAsync(response, HttpStatusCode.Created);
            await ExpectAsync(managerClient, originalDraft, HttpStatusCode.NotFound);
            await ExpectAsync(adminClient, originalDraft, HttpStatusCode.Forbidden);
            await ExpectAsync(purchasingClient, originalDraft, HttpStatusCode.Forbidden);
            using (var csrf = await client.PostAsJsonAsync(Action(originalDraft, "cancel"), new RequiredDecisionReasonRequest("test"), Token))
                await ProblemAsync(csrf, HttpStatusCode.BadRequest, "CSRF_INVALID");
            using (var noIfMatch = await SendAsync(client, HttpMethod.Post, Action(originalDraft, "cancel"), new RequiredDecisionReasonRequest("test"), key: Guid.NewGuid()))
                Assert.Equal((HttpStatusCode)428, noIfMatch.StatusCode);
            using (var invalid = await CancelAsync(client, originalDraft, Guid.NewGuid(), "   "))
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            using (var missing = await SendAsync(client, HttpMethod.Post, Action(originalDraft, "cancel"), null, originalDraft.Version, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.UnsupportedMediaType, missing.StatusCode);
            using (var missing = await SendAsync(client, HttpMethod.Post, Action(originalDraft, "cancel"), new { }, originalDraft.Version, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            using (var tampered = await SendAsync(client, HttpMethod.Post, Action(originalDraft, "cancel"), new { reason = "test", hasDownstream = false },
                originalDraft.Version, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);

            await db.Database.ExecuteSqlAsync($"INSERT [dbo].[__EFMigrationsHistory](MigrationId,ProductVersion) VALUES({unexpectedMigration},N'11.0.0');", Token);
            try
            {
                using var blocked = await CancelAsync(client, originalDraft, Guid.NewGuid());
                await ProblemAsync(blocked, HttpStatusCode.Conflict, "REQUISITION_DOWNSTREAM_BLOCKED");
            }
            finally
            {
                await db.Database.ExecuteSqlAsync($"DELETE FROM [dbo].[__EFMigrationsHistory] WHERE MigrationId={unexpectedMigration};", CancellationToken.None);
            }

            var cancelKey = Guid.NewGuid();
            fault.Enabled = true;
            using (var failed = await CancelAsync(client, originalDraft, cancelKey))
                Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            fault.Enabled = false;
            Assert.Equal(originalDraft.Version, (await CurrentAsync(originalDraft.Id)).Version);
            Assert.False(await db.Set<ApprovalAction>().AnyAsync(row => row.RequisitionId == originalDraft.Id, Token));
            Assert.False(await db.AuditLogs.AnyAsync(row => row.ResourceId == originalDraft.Id && row.Action == "requisitions.cancel", Token));
            using (var active = await SendAsync(client, HttpMethod.Post, Route, create, key: Guid.NewGuid()))
                await ProblemAsync(active, HttpStatusCode.Conflict, "ACTIVE_REQUISITION_EXISTS");

            var clicks = await Task.WhenAll(CancelAsync(client, originalDraft, cancelKey),
                CancelAsync(rival, originalDraft, Guid.NewGuid()));
            using var won = Assert.Single(clicks, value => value.StatusCode == HttpStatusCode.OK);
            using var stale = Assert.Single(clicks, value => value.StatusCode == HttpStatusCode.PreconditionFailed);
            var cancelledDraft = await ReadAsync(won, HttpStatusCode.OK);
            await VerifyCancellationAsync(originalDraft, cancelledDraft, "Draft", null);
            var record = await db.Set<IdempotencyRecord>().SingleAsync(row => row.ResourceId == originalDraft.Id &&
                row.Operation == "requisitions.cancel", Token);
            var winningKey = Guid.Parse(record.Key);
            using (var replay = await CancelAsync(client, originalDraft, winningKey, "Không còn cần"))
                Assert.Equal(cancelledDraft.Version, (await ReadAsync(replay, HttpStatusCode.OK)).Version);
            using (var changed = await CancelAsync(client, originalDraft, winningKey, "Changed"))
                await ProblemAsync(changed, HttpStatusCode.Conflict, "IDEMPOTENCY_CONFLICT");
            using (var repeated = await CancelAsync(client, cancelledDraft, Guid.NewGuid()))
                await ProblemAsync(repeated, HttpStatusCode.Conflict, "INVALID_STATE");
            using (var edit = await SendAsync(client, HttpMethod.Put, $"{Route}/{originalDraft.Id}",
                new UpdateRequisitionRequest(null, [new(product.Id, "5.000", null)]), cancelledDraft.Version))
                await ProblemAsync(edit, HttpStatusCode.Conflict, "INVALID_STATE");
            using (var submit = await SubmitAsync(client, cancelledDraft, Guid.NewGuid()))
                await ProblemAsync(submit, HttpStatusCode.Conflict, "INVALID_STATE");
            Assert.Equal(1, await CounterAsync(open));

            using var replacementResponse = await SendAsync(client, HttpMethod.Post, Route, create, key: Guid.NewGuid());
            var replacement = await ReadAsync(replacementResponse, HttpStatusCode.Created);
            Assert.NotEqual(originalDraft.Id, replacement.Id);
            Assert.NotEqual(originalDraft.Number, replacement.Number);
            Assert.Equal(2, await CounterAsync(open));
            var race = await Task.WhenAll(CancelAsync(client, replacement, Guid.NewGuid()), SubmitAsync(rival, replacement, Guid.NewGuid()));
            using var raceWinner = Assert.Single(race, value => value.StatusCode == HttpStatusCode.OK);
            using var raceLoser = Assert.Single(race, value => value.StatusCode == HttpStatusCode.PreconditionFailed);
            var final = await ReadAsync(raceWinner, HttpStatusCode.OK);
            Assert.Contains(final.Status, new[] { "PendingApproval", "Cancelled" });
            if (final.Status == "PendingApproval")
                await ExpectAsync(client, final, HttpStatusCode.Conflict);
            Assert.Equal(2, await CounterAsync(open));

            var editCycle = await NewCycleAsync(closed: false);
            using var editableResponse = await SendAsync(client, HttpMethod.Post, Route, create with { CycleId = editCycle.Id }, key: Guid.NewGuid());
            var editable = await ReadAsync(editableResponse, HttpStatusCode.Created);
            var competingEdit = await Task.WhenAll(CancelAsync(client, editable, Guid.NewGuid()), SendAsync(rival, HttpMethod.Put,
                $"{Route}/{editable.Id}", new UpdateRequisitionRequest(editable.Notes, [new(product.Id, "5.250", null)]), editable.Version));
            using var editRaceWinner = Assert.Single(competingEdit, value => value.StatusCode == HttpStatusCode.OK);
            using var editRaceLoser = Assert.Single(competingEdit, value => value.StatusCode == HttpStatusCode.PreconditionFailed);
            var afterEditRace = await ReadAsync(editRaceWinner, HttpStatusCode.OK);
            Assert.Equal(afterEditRace.Status == "Cancelled" ? "2.750" : "5.250", Assert.Single(afterEditRace.Items).Quantity);

            foreach (var status in new[] { RequisitionStatus.Returned, RequisitionStatus.Approved })
            {
                var closed = await NewCycleAsync(closed: true);
                var request = new Requisition($"QA-{code[4..24]}-{closed.Code[..4]}", closed.Id, department.Id, owner.Id,
                    "Closed and expired", [new(product.Id, unit.Id, 3.875m, null)], now.AddDays(-2));
                request.Submit(owner.Id, manager.Id, now.AddDays(-2));
                var submission = new ApprovalAction(request, null);
                var previous = status == RequisitionStatus.Returned
                    ? request.ReturnForCorrection(manager.Id, "Lý do trả về giữ nguyên", now.AddDays(-1))
                    : request.Approve(manager.Id, "Chấp thuận trước đó", now.AddDays(-1));
                db.AddRange(request, submission, previous);
                await db.SaveChangesAsync(Token);
                if (status == RequisitionStatus.Approved)
                {
                    foreach (var later in new[] { "PartiallyFulfilled", "Fulfilled" })
                    {
                        await db.Database.ExecuteSqlAsync($"UPDATE [procurement].[Requisitions] SET Status={later} WHERE Id={request.Id};", Token);
                        await ExpectAsync(client, await CurrentAsync(request.Id), HttpStatusCode.Conflict);
                    }
                    await db.Database.ExecuteSqlAsync($"UPDATE [procurement].[Requisitions] SET Status=N'Approved' WHERE Id={request.Id};", Token);
                }
                var active = await CurrentAsync(request.Id);
                if (status == RequisitionStatus.Approved)
                {
                    var events = await db.Set<OutboxMessage>().CountAsync(row => row.CreatedBy == owner.Id && row.Type == "requisition.cancelled", Token);
                    fault.Enabled = true;
                    using var failed = await CancelAsync(client, active, Guid.NewGuid());
                    fault.Enabled = false;
                    Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
                    Assert.Equal(active.Version, (await CurrentAsync(request.Id)).Version);
                    Assert.Equal(events, await db.Set<OutboxMessage>().CountAsync(row => row.CreatedBy == owner.Id && row.Type == "requisition.cancelled", Token));
                }
                using var cancelled = await CancelAsync(client, active, Guid.NewGuid());
                var value = await ReadAsync(cancelled, HttpStatusCode.OK);
                await VerifyCancellationAsync(active, value, status.ToString(), manager.Id);
                Assert.Equal(active.ApprovalHistory, value.ApprovalHistory.Take(2));
            }

            await db.Database.ExecuteSqlAsync($"UPDATE [identity].[Users] SET EmployeeId=NULL WHERE Id={owner.Id};", Token);
            using var revoked = await CancelAsync(client, originalDraft, winningKey);
            Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        }
        finally
        {
            foreach (var cycle in cycles)
            {
                var period = cycle.Code.Replace("-", "", StringComparison.Ordinal);
                await db.Database.ExecuteSqlAsync($"""
                    DELETE h FROM [procurement].[ApprovalActions] h JOIN [procurement].[Requisitions] r ON r.Id=h.RequisitionId WHERE r.CycleId={cycle.Id};
                    DELETE i FROM [procurement].[RequisitionItems] i JOIN [procurement].[Requisitions] r ON r.Id=i.RequisitionId WHERE r.CycleId={cycle.Id};
                    DELETE FROM [procurement].[Requisitions] WHERE CycleId={cycle.Id};
                    DELETE FROM [procurement].[OrderCycles] WHERE Id={cycle.Id};
                    DELETE FROM [system].[DocumentCounters] WHERE DocumentType=N'REQ' AND Period={period};
                    """, CancellationToken.None);
            }
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM [notification].[OutboxMessages] WHERE CreatedBy IN ({owner.Id},{manager.Id});
                DELETE FROM [system].[AuditLogs] WHERE ActorId IN ({owner.Id},{manager.Id},{admin.Id},{purchasing.Id});
                DELETE FROM [system].[IdempotencyRecords] WHERE UserId IN ({owner.Id},{manager.Id});
                DELETE FROM [identity].[UserSessions] WHERE UserId IN ({owner.Id},{manager.Id},{admin.Id},{purchasing.Id});
                DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId={department.Id};
                DELETE FROM [identity].[Users] WHERE Id IN ({owner.Id},{manager.Id},{admin.Id},{purchasing.Id});
                DELETE FROM [identity].[RolePermissions] WHERE RoleId={role.Id};
                DELETE FROM [identity].[Roles] WHERE Id={role.Id};
                DELETE FROM [catalog].[Products] WHERE Id={product.Id};
                DELETE FROM [catalog].[Categories] WHERE Id={category.Id};
                DELETE FROM [catalog].[UnitsOfMeasure] WHERE Id={unit.Id};
                DELETE FROM [organization].[Employees] WHERE Id IN ({person.Id},{leader.Id});
                DELETE FROM [organization].[Departments] WHERE Id={department.Id};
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

        async Task<OrderCycle> NewCycleAsync(bool closed)
        {
            var period = await FindPeriodAsync(db);
            var starts = now.AddDays(-2);
            var cycle = new OrderCycle(period.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                closed ? now.AddDays(-1) : now.AddHours(1), starts, owner.Id);
            cycle.Open(starts, owner.Id);
            if (closed) cycle.Close(now.AddDays(-1), owner.Id);
            cycles.Add(cycle);
            db.Add(cycle);
            await db.SaveChangesAsync(Token);
            return cycle;
        }

        async Task<RequisitionResponse> CurrentAsync(Guid id)
        {
            using var current = await client.GetAsync($"{Route}/{id}", Token);
            return await ReadAsync(current, HttpStatusCode.OK);
        }

        Task<long> CounterAsync(OrderCycle cycle) => db.Set<DocumentCounter>().Where(row => row.DocumentType == "REQ" &&
            row.Period == cycle.Code.Replace("-", "", StringComparison.Ordinal)).Select(row => row.LastNumber).SingleAsync(Token);

        async Task ExpectAsync(HttpClient agent, RequisitionResponse item, HttpStatusCode status)
        {
            using var response = await CancelAsync(agent, item, Guid.NewGuid());
            Assert.Equal(status, response.StatusCode);
        }

        async Task VerifyCancellationAsync(RequisitionResponse before, RequisitionResponse after, string source, Guid? recipient)
        {
            Assert.Equal("Cancelled", after.Status);
            Assert.Equal(before.Id, after.Id);
            Assert.Equal(before.Number, after.Number);
            Assert.Equal(before.SubmittedAt, after.SubmittedAt);
            Assert.Equal(before.AssignedApproverId, after.AssignedApproverId);
            Assert.Equal(Assert.Single(before.Items) with { CanChangeLine = false }, Assert.Single(after.Items));
            Assert.Equal(before.ApprovalHistory.Count + 1, after.ApprovalHistory.Count);
            var history = await db.Set<ApprovalAction>().SingleAsync(row => row.RequisitionId == after.Id &&
                row.ToStatus == RequisitionStatus.Cancelled, Token);
            Assert.Equal(source, history.FromStatus.ToString());
            Assert.Equal(owner.Id, history.ActorId);
            Assert.Equal("Không còn cần", history.Reason);
            Assert.Equal(1, await db.AuditLogs.CountAsync(row => row.ResourceId == after.Id && row.Action == "requisitions.cancel", Token));
            var prefix = $"requisition.cancelled:{history.Id:N}:";
            var events = await db.Set<OutboxMessage>().Where(row => row.EventKey.StartsWith(prefix)).Select(row => row.EventKey).ToArrayAsync(Token);
            if (recipient is { } id) Assert.Equal($"{prefix}{id:N}", Assert.Single(events));
            else Assert.Empty(events);
        }
    }

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, RequisitionResponse item, Guid key, string reason = "  Không còn cần  ") =>
        SendAsync(client, HttpMethod.Post, Action(item, "cancel"), new RequiredDecisionReasonRequest(reason), item.Version, key);

    private sealed class CancellationReplayFailure : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context?.ChangeTracker.Entries<IdempotencyRecord>().Any(entry =>
                    entry.State == EntityState.Added && entry.Entity.Operation == "requisitions.cancel") == true)
                throw new InvalidOperationException("Fixture failure before writing cancellation replay.");

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
