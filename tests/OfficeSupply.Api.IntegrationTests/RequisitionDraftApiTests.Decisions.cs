using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Domain.Catalog;
using OfficeSupply.Domain.Organization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Outbox;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class RequisitionDraftApiTests
{
    [Fact]
    public async Task Decisions_RealSqlProtectsScopeHistoryAtomicityAndActiveSlot()
    {
        string? failure = null;
        using var original = CreateHost();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddScoped<IOutboxWriter>(sp =>
            {
                var context = sp.GetRequiredService<OfficeSupplyDbContext>();
                return new DecisionFailureWriter(context, new SqlOutboxWriter(context, TimeProvider.System), () => failure);
            })));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var now = DateTimeOffset.UtcNow;
        var code = $"S36-{Guid.NewGuid():N}";
        var grantRole = new ApplicationRole { Name = code, CreatedAt = now };
        var password = Guid.NewGuid().ToString("N");
        var department = new Department(code, "Approval fixture", now, null);
        var otherDepartment = new Department(code + "-B", "Approval other department", now, null);
        var employee = new Employee(code, "Requester", code + "@example.test", department, now, null);
        var approver = new Employee(code + "-M", "Approver", code + "-m@example.test", department, now, null);
        var unassigned = new Employee(code + "-U", "Unassigned manager", code + "-u@example.test", department, now, null);
        var outsider = new Employee(code + "-O", "Other department manager", code + "-o@example.test", otherDepartment, now, null);
        var requester = NewUser("-Owner", employee.Id);
        var manager = NewUser("-Manager", approver.Id);
        var peer = NewUser("-Peer", unassigned.Id);
        var outsiderManager = NewUser("-Other", outsider.Id);
        var admin = NewUser("-Admin", null);
        var category = new Category(code, "Approval catalog", now, requester.Id);
        var unit = new UnitOfMeasure(code, "Box", now, requester.Id);
        var product = new Product(new(code, "Pen", category.Id, unit.Id, null, 0), now, requester.Id);
        var fixtures = new List<Requisition>();
        using var client = Client(factory);
        using var rival = Client(factory);
        using var peerClient = Client(factory);
        using var outsiderClient = Client(factory);
        using var ownerClient = Client(factory);
        using var adminClient = Client(factory);
        try
        {
            db.AddRange(department, otherDepartment, employee, approver, unassigned, outsider, category, unit, product);
            await db.SaveChangesAsync(Token);
            Assert.True((await roles.CreateAsync(grantRole)).Succeeded);
            foreach (var account in new[] { requester, manager, peer, outsiderManager, admin })
            {
                Assert.True((await users.CreateAsync(account, password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(account, account == admin ? "SystemAdmin" : "DepartmentManager")).Succeeded);
            }
            await db.Database.ExecuteSqlAsync($"""
                INSERT [identity].[RolePermissions](RoleId,PermissionId,Scope)
                SELECT {grantRole.Id},Id,N'Department' FROM [identity].[Permissions] WHERE [Key]=N'requisitions.approve';
                INSERT [identity].[UserRoles](UserId,RoleId)
                VALUES ({manager.Id},{grantRole.Id}),({requester.Id},{grantRole.Id}),({peer.Id},{grantRole.Id}),({outsiderManager.Id},{grantRole.Id});
                """, Token);
            db.AddRange(new DepartmentManager(department.Id, manager.Id), new DepartmentManager(department.Id, peer.Id),
                new DepartmentManager(department.Id, requester.Id), new DepartmentManager(otherDepartment.Id, outsiderManager.Id));
            await db.SaveChangesAsync(Token);
            foreach (var (agent, account) in new[] { (client, manager), (rival, manager), (peerClient, peer),
                         (outsiderClient, outsiderManager), (ownerClient, requester), (adminClient, admin) })
            {
                using var login = await SendAsync(agent, HttpMethod.Post, "/api/v1/auth/login", new LoginRequest(account.UserName ?? "", password));
                Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            }

            var first = await PendingAsync(manager.Id);
            var second = await PendingAsync(manager.Id);
            var third = await PendingAsync(manager.Id);
            var peerPending = await PendingAsync(peer.Id);
            var otherPending = await PendingAsync(outsiderManager.Id);
            var queue = await QueueAsync(client, "&pageSize=1");
            Assert.Equal(3, queue.TotalCount);
            Assert.Single(queue.Items);
            Assert.Single((await QueueAsync(client, $"&cycleId={first.CycleId}")).Items);
            Assert.Empty((await QueueAsync(client, $"&cycleId={peerPending.CycleId}")).Items);
            Assert.Empty((await QueueAsync(client, $"&cycleId={otherPending.CycleId}")).Items);
            using (var wrong = await DecideAsync(peerClient, first, "approve", null, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
            using (var wrong = await DecideAsync(outsiderClient, first, "approve", null, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
            using (var wrong = await DecideAsync(adminClient, first, "approve", null, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
            using (var wrong = await DecideAsync(ownerClient, first, "approve", null, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
            await db.Database.ExecuteSqlAsync($"UPDATE [procurement].[Requisitions] SET AssignedApproverId={requester.Id} WHERE Id={first.Id};", Token);
            using (var self = await DecideAsync(ownerClient, first, "approve", null, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.NotFound, self.StatusCode);
            Assert.Empty((await QueueAsync(ownerClient, "")).Items);
            await db.Database.ExecuteSqlAsync($"UPDATE [procurement].[Requisitions] SET AssignedApproverId={manager.Id} WHERE Id={first.Id};", Token);
            using (var refreshed = await client.GetAsync($"{Route}/{first.Id}", Token))
                first = await ReadAsync(refreshed, HttpStatusCode.OK);
            using (var missing = await SendAsync(client, HttpMethod.Post, Action(first, "approve"), new DecideRequisitionRequest(null), key: Guid.NewGuid()))
                Assert.Equal((HttpStatusCode)428, missing.StatusCode);
            using (var missing = await client.PostAsJsonAsync(Action(first, "approve"), new DecideRequisitionRequest(null), Token))
                await ProblemAsync(missing, HttpStatusCode.BadRequest, "CSRF_INVALID");
            using (var badBody = await SendAsync(client, HttpMethod.Post, Action(first, "approve"), new { actorId = requester.Id }, first.Version, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.BadRequest, badBody.StatusCode);
            foreach (var action in new[] { "reject", "return" })
            {
                using var blank = await DecideAsync(client, first, action, "  ", Guid.NewGuid());
                Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
            }
            using (var oversized = await DecideAsync(client, first, "approve", new string('x', 1001), Guid.NewGuid()))
                await ProblemAsync(oversized, HttpStatusCode.BadRequest, "VALIDATION_FAILED");

            await db.Database.ExecuteSqlAsync($"UPDATE [identity].[Users] SET IsActive=0 WHERE Id={manager.Id};", Token);
            using (var inactive = await DecideAsync(client, first, "approve", null, Guid.NewGuid()))
                Assert.Contains(inactive.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
            await db.Database.ExecuteSqlAsync($"UPDATE [identity].[Users] SET IsActive=1 WHERE Id={manager.Id};", Token);
            using (var login = await SendAsync(client, HttpMethod.Post, "/api/v1/auth/login", new LoginRequest(manager.UserName ?? "", password)))
                Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);

            await VerifyConcurrentRevocationAsync(first, revokeGrant: false);
            await VerifyConcurrentRevocationAsync(first, revokeGrant: true);

            var approveKey = Guid.NewGuid();
            foreach (var effect in new[] { "history", "audit", "outbox" })
            {
                failure = effect;
                using var failed = await DecideAsync(client, first, "approve", null, approveKey);
                Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
                failure = null;
                using var unchanged = await client.GetAsync($"{Route}/{first.Id}", Token);
                var actual = await ReadAsync(unchanged, HttpStatusCode.OK);
                Assert.Equal(first.Version, actual.Version);
                Assert.Equal("PendingApproval", actual.Status);
                Assert.Single(actual.ApprovalHistory);
                Assert.False(await db.AuditLogs.AnyAsync(row => row.ResourceId == first.Id, Token));
                Assert.False(await db.Set<OutboxMessage>().AnyAsync(row => row.CreatedBy == manager.Id, Token));
                Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(row => row.ResourceId == first.Id, Token));
            }

            using var approval = await DecideAsync(client, first, "approve", null, approveKey);
            var approved = await ReadAsync(approval, HttpStatusCode.OK);
            await VerifyOutcomeAsync(approved, first, "Approved", null, "requisition.approved");
            using var replay = await DecideAsync(client, first, "approve", null, approveKey);
            Assert.Equal(approved.Version, (await ReadAsync(replay, HttpStatusCode.OK)).Version);
            using (var mismatched = await DecideAsync(client, first, "approve", "new reason", approveKey))
                await ProblemAsync(mismatched, HttpStatusCode.Conflict, "IDEMPOTENCY_CONFLICT");
            using (var repeated = await DecideAsync(client, approved, "approve", null, Guid.NewGuid()))
                await ProblemAsync(repeated, HttpStatusCode.Conflict, "INVALID_STATE");
            using var rejection = await DecideAsync(client, second, "reject", "  Không phù hợp  ", Guid.NewGuid());
            await VerifyOutcomeAsync(await ReadAsync(rejection, HttpStatusCode.OK), second, "Rejected", "Không phù hợp", "requisition.rejected");
            using var returned = await DecideAsync(client, third, "return", "Bổ sung lý do", Guid.NewGuid());
            var returnedDetail = await ReadAsync(returned, HttpStatusCode.OK);
            await VerifyOutcomeAsync(returnedDetail, third, "Returned", "Bổ sung lý do", "requisition.returned");
            using (var edit = await SendAsync(ownerClient, HttpMethod.Put, $"{Route}/{third.Id}",
                new UpdateRequisitionRequest("new note", [new(product.Id, "8.000", null)]), returnedDetail.Version))
                await ProblemAsync(edit, HttpStatusCode.Conflict, "INVALID_STATE");
            Assert.Empty((await QueueAsync(client, "")).Items);
            Assert.Single((await QueueAsync(peerClient, "")).Items);
            Assert.Single((await QueueAsync(outsiderClient, "")).Items);

            await VerifySlotAsync(first, occupied: true);
            await VerifySlotAsync(second, occupied: false);
            await VerifySlotAsync(third, occupied: true);

            var concurrent = await PendingAsync(manager.Id);
            var competing = await Task.WhenAll(
                DecideAsync(client, concurrent, "approve", null, Guid.NewGuid()),
                DecideAsync(rival, concurrent, "reject", "Sai", Guid.NewGuid()));
            using var winning = Assert.Single(competing, response => response.StatusCode == HttpStatusCode.OK);
            using var losing = Assert.Single(competing, response => response.StatusCode == HttpStatusCode.PreconditionFailed);
            var committed = await ReadAsync(winning, HttpStatusCode.OK);
            Assert.Contains(committed.Status, new[] { "Approved", "Rejected" });
            await VerifyOutcomeAsync(committed, concurrent, committed.Status, committed.Status == "Approved" ? null : "Sai",
                committed.Status == "Approved" ? "requisition.approved" : "requisition.rejected");

            await db.Database.ExecuteSqlAsync($"DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId={department.Id} AND UserId={manager.Id};", Token);
            using var revokedReplay = await DecideAsync(client, first, "approve", null, approveKey);
            Assert.Equal(HttpStatusCode.NotFound, revokedReplay.StatusCode);
        }
        finally
        {
            foreach (var fixture in fixtures)
            {
                await db.Database.ExecuteSqlAsync($"""
                    DELETE h FROM [procurement].[ApprovalActions] h JOIN [procurement].[Requisitions] r ON h.RequisitionId=r.Id WHERE r.CycleId={fixture.CycleId};
                    DELETE i FROM [procurement].[RequisitionItems] i JOIN [procurement].[Requisitions] r ON i.RequisitionId=r.Id WHERE r.CycleId={fixture.CycleId};
                    DELETE FROM [procurement].[Requisitions] WHERE CycleId={fixture.CycleId};
                    DELETE FROM [procurement].[OrderCycles] WHERE Id={fixture.CycleId};
                    """, CancellationToken.None);
            }
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM [notification].[OutboxMessages] WHERE CreatedBy={manager.Id};
                DELETE FROM [system].[IdempotencyRecords] WHERE UserId={manager.Id};
                DELETE FROM [system].[AuditLogs] WHERE ActorId IN ({requester.Id},{manager.Id},{peer.Id},{outsiderManager.Id},{admin.Id});
                DELETE FROM [identity].[UserSessions] WHERE UserId IN ({requester.Id},{manager.Id},{peer.Id},{outsiderManager.Id},{admin.Id});
                DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId IN ({department.Id},{otherDepartment.Id});
                DELETE FROM [identity].[Users] WHERE Id IN ({requester.Id},{manager.Id},{peer.Id},{outsiderManager.Id},{admin.Id});
                DELETE FROM [identity].[RolePermissions] WHERE RoleId={grantRole.Id};
                DELETE FROM [identity].[Roles] WHERE Id={grantRole.Id};
                DELETE FROM [catalog].[Products] WHERE Id={product.Id};
                DELETE FROM [catalog].[Categories] WHERE Id={category.Id};
                DELETE FROM [catalog].[UnitsOfMeasure] WHERE Id={unit.Id};
                DELETE FROM [organization].[Employees] WHERE Id IN ({employee.Id},{approver.Id},{unassigned.Id},{outsider.Id});
                DELETE FROM [organization].[Departments] WHERE Id IN ({department.Id},{otherDepartment.Id});
                """, CancellationToken.None);
        }

        ApplicationUser NewUser(string suffix, Guid? employeeId) => new()
        {
            UserName = code + suffix,
            EmployeeId = employeeId,
            Email = code + suffix + "@example.test",
            CreatedAt = now,
            MustChangePassword = false
        };

        async Task<RequisitionResponse> PendingAsync(Guid assignee)
        {
            var date = await FindPeriodAsync(db);
            var createdAt = now.AddDays(-2);
            var cycle = new OrderCycle(date.ToString("yyyy-MM", CultureInfo.InvariantCulture), now.AddDays(-1), createdAt, requester.Id);
            cycle.Open(createdAt, requester.Id);
            cycle.Close(now, requester.Id);
            var targetDepartment = assignee == outsiderManager.Id ? otherDepartment.Id : department.Id;
            var pending = new Requisition($"QA-{code[4..24]}-{fixtures.Count}", cycle.Id, targetDepartment, requester.Id,
                "Pending fixture", [new(product.Id, unit.Id, 7.250m, null)], createdAt);
            pending.Submit(requester.Id, assignee, createdAt.AddMinutes(1));
            fixtures.Add(pending);
            db.AddRange(cycle, pending, new ApprovalAction(pending, "Submitted"));
            await db.SaveChangesAsync(Token);
            using var detail = await (assignee == outsiderManager.Id ? outsiderClient : client).GetAsync($"{Route}/{pending.Id}", Token);
            return await ReadAsync(detail, HttpStatusCode.OK);
        }

        async Task VerifyOutcomeAsync(RequisitionResponse result, RequisitionResponse initial,
            string status, string? reason, string eventType)
        {
            Assert.Equal(status, result.Status);
            Assert.Equal(initial.Number, result.Number);
            Assert.Equal(initial.SubmittedAt, result.SubmittedAt);
            Assert.Equal(initial.AssignedApproverId, result.AssignedApproverId);
            Assert.NotEqual(initial.Version, result.Version);
            Assert.Equal(Assert.Single(initial.Items), Assert.Single(result.Items));
            Assert.Equal(2, result.ApprovalHistory.Count);
            Assert.Equal("PendingApproval", result.ApprovalHistory[0].ToStatus);
            Assert.Equal(manager.Id, result.ApprovalHistory[1].ActorId);
            Assert.Equal(reason, result.ApprovalHistory[1].Reason);
            var history = await db.Set<ApprovalAction>().SingleAsync(row => row.RequisitionId == initial.Id &&
                row.FromStatus == RequisitionStatus.PendingApproval, Token);
            Assert.Equal(status, history.ToStatus.ToString());
            var audit = await db.AuditLogs.SingleAsync(row => row.ResourceId == initial.Id, Token);
            Assert.Equal(history.OccurredAt, audit.OccurredAt);
            var eventKey = $"{eventType}:{history.Id:N}:{requester.Id:N}";
            var notification = await db.Set<OutboxMessage>().SingleAsync(row => row.EventKey == eventKey, Token);
            using var payload = JsonDocument.Parse(notification.Payload);
            Assert.Equal(requester.Id, payload.RootElement.GetProperty("recipientUserId").GetGuid());
            Assert.Equal(1, await db.Set<IdempotencyRecord>().CountAsync(row => row.ResourceId == initial.Id, Token));
        }

        async Task VerifySlotAsync(RequisitionResponse existing, bool occupied)
        {
            var number = $"QA-SLOT-{Guid.NewGuid():N}"[..28];
            var operation = () => db.Database.ExecuteSqlAsync($"""
                INSERT [procurement].[Requisitions](Id,Number,CycleId,DepartmentId,RequestedBy,Status,CreatedAt)
                VALUES ({Guid.NewGuid()},{number},{existing.CycleId},{existing.DepartmentId},{requester.Id},N'Draft',{now});
                """, Token);
            if (occupied)
            {
                var conflict = await Assert.ThrowsAsync<SqlException>(operation);
                Assert.Equal(2601, conflict.Number);
                Assert.Contains("UX_Requisitions_ActiveCycleDepartment", conflict.Message, StringComparison.Ordinal);
            }
            else Assert.Equal(1, await operation());
        }

        async Task VerifyConcurrentRevocationAsync(RequisitionResponse pending, bool revokeGrant)
        {
            var connection = db.Database.GetConnectionString() ?? throw new InvalidOperationException("Test connection missing.");
            await using var locker = new SqlConnection(connection);
            await using var observer = new SqlConnection(connection);
            await locker.OpenAsync(Token);
            await observer.OpenAsync(Token);
            Assert.Equal("VPP_VIBE_TEST_DB", locker.Database);
            await using var transaction = (SqlTransaction)await locker.BeginTransactionAsync(Token);
            await using var change = locker.CreateCommand();
            change.Transaction = transaction;
            change.CommandText = revokeGrant
                ? "DELETE FROM [identity].[RolePermissions] WHERE RoleId=@role;"
                : "DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId=@department AND UserId=@actor;";
            change.Parameters.Add("@role", SqlDbType.UniqueIdentifier).Value = grantRole.Id;
            change.Parameters.Add("@department", SqlDbType.UniqueIdentifier).Value = department.Id;
            change.Parameters.Add("@actor", SqlDbType.UniqueIdentifier).Value = manager.Id;
            Assert.Equal(1, await change.ExecuteNonQueryAsync(Token));
            var decision = DecideAsync(rival, pending, "approve", null, Guid.NewGuid());
            await using var blocked = observer.CreateCommand();
            blocked.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id=@spid AND wait_type LIKE N'LCK%';";
            blocked.Parameters.Add("@spid", SqlDbType.Int).Value = locker.ServerProcessId;
            var waited = false;
            for (var attempt = 0; attempt < 120 && !decision.IsCompleted; attempt++)
            {
                waited = Convert.ToInt32(await blocked.ExecuteScalarAsync(Token), CultureInfo.InvariantCulture) > 0;
                if (waited) break;
                await Task.Delay(25, Token);
            }
            await transaction.CommitAsync(Token);
            using var response = await decision;
            Assert.True(waited, "The decision must wait for the competing revocation.");
            Assert.Equal(revokeGrant ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound, response.StatusCode);
            Assert.Empty((await QueueAsync(client, "")).Items);
            if (revokeGrant)
                await db.Database.ExecuteSqlAsync($"""
                    INSERT [identity].[RolePermissions](RoleId,PermissionId,Scope)
                    SELECT {grantRole.Id},Id,N'Department' FROM [identity].[Permissions] WHERE [Key]=N'requisitions.approve';
                    """, Token);
            else
                await db.Database.ExecuteSqlAsync($"""
                    INSERT [organization].[DepartmentManagers](DepartmentId,UserId) VALUES ({department.Id},{manager.Id});
                    """, Token);
        }
    }

    private static string Action(RequisitionResponse requisition, string action) => $"{Route}/{requisition.Id}/{action}";

    private static Task<HttpResponseMessage> DecideAsync(HttpClient client, RequisitionResponse requisition, string action,
        string? reason, Guid key) =>
        SendAsync(client, HttpMethod.Post, Action(requisition, action), new DecideRequisitionRequest(reason), requisition.Version, key);

    private static async Task<RequisitionPageResponse> QueueAsync(HttpClient client, string filters) =>
        Assert.IsType<RequisitionPageResponse>(await client.GetFromJsonAsync<RequisitionPageResponse>($"{Route}?assignedToMe=true{filters}", Token));

    private sealed class DecisionFailureWriter(OfficeSupplyDbContext db, IOutboxWriter inner, Func<string?> failure) : IOutboxWriter
    {
        public void Stage<TData>(OutboxEvent message, TData data, CancellationToken cancellationToken) where TData : class
        {
            inner.Stage(message, data, cancellationToken);
            switch (failure())
            {
                case "outbox":
                    inner.Stage(message, data, cancellationToken);
                    break;
                case "audit":
                    db.Add(new AuditLog
                    {
                        Action = new string('x', 2000),
                        ResourceType = "Fixture",
                        OccurredAt = message.OccurredAt,
                        CorrelationId = "s36-failure"
                    });
                    break;
                case "history":
                    var draft = new Requisition("QA-INVALID", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
                        [new(Guid.NewGuid(), Guid.NewGuid(), 1m, null)], message.OccurredAt);
                    draft.Submit(draft.RequestedBy, Guid.NewGuid(), message.OccurredAt);
                    db.Add(new ApprovalAction(draft, null));
                    break;
            }
        }
    }
}
