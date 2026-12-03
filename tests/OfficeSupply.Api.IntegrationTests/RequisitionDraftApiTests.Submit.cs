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
    public async Task Submit_RealSqlAuthorizesAndCommitsOneOccurrenceUnderContention()
    {
        var duplicateOutbox = false;
        var clock = new SubmissionClock();
        using var original = CreateHost();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddScoped<IOutboxWriter>(sp => new DuplicateSubmissionEvent(
                new SqlOutboxWriter(sp.GetRequiredService<OfficeSupplyDbContext>(), clock), () => duplicateOutbox));
        }));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var now = clock.GetUtcNow();
        var code = $"S35-{Guid.NewGuid():N}";
        var role = new ApplicationRole { Name = code, CreatedAt = now };
        var password = Guid.NewGuid().ToString("N");
        var department = new Department(code, "Phòng thử nộp", now, null);
        var employee = new Employee(code, "Người nộp", code + "@example.test", department, now, null);
        var reviewer = new Employee(code + "-M", "Người duyệt", code + "-m@example.test", department, now, null);
        var alternate = new Employee(code + "-A", "Người duyệt thứ hai", code + "-a@example.test", department, now, null);
        var owner = NewUser("-Owner", employee.Id);
        var manager = NewUser("-Manager", reviewer.Id);
        var otherManager = NewUser("-Other", alternate.Id);
        var category = new Category(code, "Vật phẩm thử nộp", now, owner.Id);
        var unit = new UnitOfMeasure(code, "Hộp", now, owner.Id);
        var product = new Product(new(code, "Bút", category.Id, unit.Id, null, 0), now, owner.Id);
        var period = await FindPeriodAsync(db);
        var cycle = new OrderCycle(period.ToString("yyyy-MM", CultureInfo.InvariantCulture), now.AddMinutes(5), now, owner.Id);
        cycle.Open(now, owner.Id);
        var requisition = new Requisition($"QA-{code[4..24]}", cycle.Id, department.Id, owner.Id, "Giữ ghi chú",
            [new(product.Id, unit.Id, 5.750m, "Giữ lý do dòng")], now);
        var route = $"{Route}/{requisition.Id}/submit";
        var detailRoute = $"{Route}/{requisition.Id}";
        var request = new SubmitRequisitionRequest("  Kỳ tháng này  ");
        using var client = Client(factory);
        using var rival = Client(factory);
        using var colleague = Client(factory);
        try
        {
            db.AddRange(department, employee, reviewer, alternate, category, unit, product);
            await db.SaveChangesAsync(Token);
            Assert.True((await roles.CreateAsync(role)).Succeeded);
            foreach (var account in new[] { owner, manager, otherManager })
            {
                Assert.True((await users.CreateAsync(account, password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(account, "DepartmentManager")).Succeeded);
            }

            db.AddRange(cycle, requisition, new DepartmentManager(department.Id, owner.Id));
            await db.SaveChangesAsync(Token);
            foreach (var (agent, account) in new[] { (client, owner), (rival, owner), (colleague, manager) })
            {
                using var login = await SendAsync(agent, HttpMethod.Post, "/api/v1/auth/login", new LoginRequest(account.UserName ?? "", password));
                Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            }

            using var detail = await client.GetAsync(detailRoute, Token);
            var draft = await ReadAsync(detail, HttpStatusCode.OK);
            using (var missingVersion = await SendAsync(client, HttpMethod.Post, route, request, key: Guid.NewGuid()))
                Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
            using (var missingCsrf = await client.PostAsJsonAsync(route, request, Token))
                await ProblemAsync(missingCsrf, HttpStatusCode.BadRequest, "CSRF_INVALID");
            using (var tampered = await SendAsync(client, HttpMethod.Post, route, new { reason = "x", status = "Approved" }, draft.Version, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
            using (var foreign = await SendAsync(colleague, HttpMethod.Post, route, request, draft.Version, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

            await GiveDepartmentGrantAsync(owner.Id);
            await GiveDepartmentGrantAsync(otherManager.Id);
            db.Add(new DepartmentManager(department.Id, manager.Id));
            await db.SaveChangesAsync(Token);
            using (var missingApprover = await SendAsync(client, HttpMethod.Post, route, request, draft.Version, Guid.NewGuid()))
                await ProblemAsync(missingApprover, HttpStatusCode.Conflict, "NO_ELIGIBLE_APPROVER");

            await GiveDepartmentGrantAsync(manager.Id);
            db.Add(new DepartmentManager(department.Id, otherManager.Id));
            await db.SaveChangesAsync(Token);
            using (var ambiguous = await SendAsync(client, HttpMethod.Post, route, request, draft.Version, Guid.NewGuid()))
                await ProblemAsync(ambiguous, HttpStatusCode.Conflict, "AMBIGUOUS_APPROVER");
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId={department.Id} AND UserId={otherManager.Id};
                UPDATE [catalog].[UnitsOfMeasure] SET IsActive=0 WHERE Id={unit.Id};
                """, Token);
            using (var invalidLine = await SendAsync(client, HttpMethod.Post, route, request, draft.Version, Guid.NewGuid()))
                await ProblemAsync(invalidLine, HttpStatusCode.Conflict, "REQUISITION_ITEMS_NOT_SUBMITTABLE");
            await db.Database.ExecuteSqlAsync($"UPDATE [catalog].[UnitsOfMeasure] SET IsActive=1 WHERE Id={unit.Id};", Token);

            using (var lostToClose = await SubmitWhileBlockedAsync("""
                UPDATE [procurement].[OrderCycles] SET Status=N'Closed' WHERE Id=@cycle;
                """, draft.Version))
                await ProblemAsync(lostToClose, HttpStatusCode.Conflict, "INVALID_STATE");
            await db.Database.ExecuteSqlAsync($"UPDATE [procurement].[OrderCycles] SET Status=N'Open' WHERE Id={cycle.Id};", Token);

            using (var lostManager = await SubmitWhileBlockedAsync("""
                DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId=@department AND UserId=@manager;
                """, draft.Version))
                await ProblemAsync(lostManager, HttpStatusCode.Conflict, "NO_ELIGIBLE_APPROVER");
            await db.Database.ExecuteSqlAsync($"""
                INSERT [organization].[DepartmentManagers](DepartmentId,UserId) VALUES ({department.Id},{manager.Id});
                """, Token);

            using (var lostToEdit = await SubmitWhileBlockedAsync("""
                SELECT Id FROM [procurement].[OrderCycles] WITH (UPDLOCK, ROWLOCK, INDEX(PK_OrderCycles)) WHERE Id=@cycle;
                UPDATE [procurement].[Requisitions] SET Notes=N'Ghi chu da sua' WHERE Id=@draft;
                """, draft.Version))
                await ProblemAsync(lostToEdit, HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");
            using (var afterEdit = await client.GetAsync(detailRoute, Token))
                draft = await ReadAsync(afterEdit, HttpStatusCode.OK);

            using (var waitedPastDeadline = await SubmitWhileBlockedAsync("""
                SELECT Id FROM [procurement].[OrderCycles] WITH (UPDLOCK, ROWLOCK, INDEX(PK_OrderCycles)) WHERE Id=@cycle;
                """, draft.Version, () => clock.Set(cycle.DeadlineAt)))
                await ProblemAsync(waitedPastDeadline, HttpStatusCode.Conflict, "DEADLINE_EXCEEDED");
            clock.Set(cycle.DeadlineAt);
            using (var atDeadline = await SendAsync(client, HttpMethod.Post, route, request, draft.Version, Guid.NewGuid()))
                await ProblemAsync(atDeadline, HttpStatusCode.Conflict, "DEADLINE_EXCEEDED");
            clock.Set(cycle.DeadlineAt.AddTicks(-1));

            var key = Guid.NewGuid();
            duplicateOutbox = true;
            using (var rolledBack = await SendAsync(client, HttpMethod.Post, route, request, draft.Version, key))
                Assert.Equal(HttpStatusCode.InternalServerError, rolledBack.StatusCode);
            duplicateOutbox = false;
            using (var afterFailure = await client.GetAsync(detailRoute, Token))
                Assert.Equal(draft.Version, (await ReadAsync(afterFailure, HttpStatusCode.OK)).Version);
            Assert.False(await db.Set<ApprovalAction>().AnyAsync(row => row.RequisitionId == requisition.Id, Token));
            Assert.False(await db.AuditLogs.AnyAsync(row => row.ResourceId == requisition.Id, Token));
            Assert.False(await db.Set<OutboxMessage>().AnyAsync(row => row.CreatedBy == owner.Id, Token));
            Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(row => row.UserId == owner.Id, Token));

            var competingWrites = await Task.WhenAll(
                SendAsync(client, HttpMethod.Post, route, request, draft.Version, key),
                SendAsync(rival, HttpMethod.Put, detailRoute,
                    new UpdateRequisitionRequest(draft.Notes, [new(product.Id, "8.125", "Giữ lý do dòng")]), draft.Version));
            using var firstSubmission = competingWrites[0];
            using var competingEdit = competingWrites[1];
            await ProblemAsync(Assert.Single(competingWrites, item => item.StatusCode != HttpStatusCode.OK),
                HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");
            var editedBeforeSubmission = competingEdit.StatusCode == HttpStatusCode.OK;
            HttpResponseMessage acceptedSubmission = firstSubmission;
            if (editedBeforeSubmission)
            {
                draft = await ReadAsync(competingEdit, HttpStatusCode.OK);
                Assert.Equal("8.125", Assert.Single(draft.Items).Quantity);
                var competingSubmissions = await Task.WhenAll(
                    SendAsync(client, HttpMethod.Post, route, request, draft.Version, key),
                    SendAsync(rival, HttpMethod.Post, route, request, draft.Version, Guid.NewGuid()));
                acceptedSubmission = Assert.Single(competingSubmissions, item => item.StatusCode == HttpStatusCode.OK);
                using var staleSubmission = Assert.Single(competingSubmissions, item => item.StatusCode != HttpStatusCode.OK);
                await ProblemAsync(staleSubmission, HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");
            }
            using var winning = acceptedSubmission;
            var submitted = await ReadAsync(winning, HttpStatusCode.OK);
            Assert.Equal("PendingApproval", submitted.Status);
            Assert.Equal(manager.Id, submitted.AssignedApproverId);
            Assert.Equal(cycle.DeadlineAt.AddTicks(-1), submitted.SubmittedAt);
            Assert.Equal(draft.Number, submitted.Number);
            Assert.Equal(Assert.Single(draft.Items).Id, Assert.Single(submitted.Items).Id);
            Assert.Equal(editedBeforeSubmission ? "8.125" : "5.750", Assert.Single(submitted.Items).Quantity);
            var savedLine = await db.Set<RequisitionItem>().AsNoTracking().SingleAsync(row => row.RequisitionId == requisition.Id, Token);
            Assert.Equal(editedBeforeSubmission ? 8.125m : 5.750m, savedLine.Quantity);
            Assert.False(Assert.Single(submitted.Items).CanChangeLine);
            using (var editAfterSubmission = await SendAsync(client, HttpMethod.Put, detailRoute,
                new UpdateRequisitionRequest(null, [new(product.Id, "8.000", null)]), submitted.Version))
                await ProblemAsync(editAfterSubmission, HttpStatusCode.Conflict, "INVALID_STATE");

            var history = await db.Set<ApprovalAction>().SingleAsync(row => row.RequisitionId == requisition.Id, Token);
            Assert.Equal("Kỳ tháng này", history.Reason);
            Assert.Equal(owner.Id, history.ActorId);
            Assert.Equal(submitted.SubmittedAt, history.OccurredAt);
            Assert.Equal(RequisitionStatus.Draft, history.FromStatus);
            Assert.Equal(RequisitionStatus.PendingApproval, history.ToStatus);
            var audits = await db.AuditLogs.Where(row => row.ResourceId == requisition.Id).ToArrayAsync(Token);
            Assert.Equal(editedBeforeSubmission ? 2 : 1, audits.Length);
            var audit = Assert.Single(audits, row => row.Action == "requisitions.submit");
            Assert.Equal("requisitions.submit", audit.Action);
            Assert.Equal(history.OccurredAt, audit.OccurredAt);
            var notification = await db.Set<OutboxMessage>().SingleAsync(row => row.CreatedBy == owner.Id, Token);
            Assert.Equal($"requisition.submitted:{history.Id:N}:{manager.Id:N}", notification.EventKey);
            using var payload = JsonDocument.Parse(notification.Payload);
            Assert.Equal(manager.Id, payload.RootElement.GetProperty("recipientUserId").GetGuid());
            Assert.Equal(history.OccurredAt, payload.RootElement.GetProperty("occurredAt").GetDateTimeOffset());
            Assert.DoesNotContain("Kỳ tháng này", notification.Payload, StringComparison.Ordinal);

            var record = await db.Set<IdempotencyRecord>().SingleAsync(row => row.ResourceId == requisition.Id, Token);
            var winningKey = Guid.Parse(record.Key);
            await db.Database.ExecuteSqlAsync($"UPDATE [procurement].[OrderCycles] SET Status=N'Closed' WHERE Id={cycle.Id};", Token);
            using (var replay = await SendAsync(client, HttpMethod.Post, route, new SubmitRequisitionRequest("Kỳ tháng này"), draft.Version, winningKey))
                Assert.Equal(submitted.Version, (await ReadAsync(replay, HttpStatusCode.OK)).Version);
            using (var different = await SendAsync(client, HttpMethod.Post, route, new SubmitRequisitionRequest(null), draft.Version, winningKey))
                await ProblemAsync(different, HttpStatusCode.Conflict, "IDEMPOTENCY_CONFLICT");
            using (var newAttempt = await SendAsync(client, HttpMethod.Post, route, request, submitted.Version, Guid.NewGuid()))
                await ProblemAsync(newAttempt, HttpStatusCode.Conflict, "INVALID_STATE");
            await db.Database.ExecuteSqlAsync($"UPDATE [identity].[Users] SET EmployeeId=NULL WHERE Id={owner.Id};", Token);
            using (var deniedReplay = await SendAsync(client, HttpMethod.Post, route, request, draft.Version, winningKey))
                Assert.Equal(HttpStatusCode.Forbidden, deniedReplay.StatusCode);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE FROM [procurement].[ApprovalActions] WHERE RequisitionId={requisition.Id};
                DELETE FROM [procurement].[RequisitionItems] WHERE RequisitionId={requisition.Id};
                DELETE FROM [procurement].[Requisitions] WHERE Id={requisition.Id};
                DELETE FROM [procurement].[OrderCycles] WHERE Id={cycle.Id};
                DELETE FROM [notification].[OutboxMessages] WHERE CreatedBy={owner.Id};
                DELETE FROM [system].[AuditLogs] WHERE ActorId IN ({owner.Id},{manager.Id},{otherManager.Id});
                DELETE FROM [system].[IdempotencyRecords] WHERE UserId={owner.Id};
                DELETE FROM [identity].[UserSessions] WHERE UserId IN ({owner.Id},{manager.Id},{otherManager.Id});
                DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId={department.Id};
                DELETE FROM [identity].[Users] WHERE Id IN ({owner.Id},{manager.Id},{otherManager.Id});
                DELETE FROM [identity].[RolePermissions] WHERE RoleId={role.Id};
                DELETE FROM [identity].[Roles] WHERE Id={role.Id};
                DELETE FROM [catalog].[Products] WHERE Id={product.Id};
                DELETE FROM [catalog].[Categories] WHERE Id={category.Id};
                DELETE FROM [catalog].[UnitsOfMeasure] WHERE Id={unit.Id};
                DELETE FROM [organization].[Employees] WHERE Id IN ({employee.Id},{reviewer.Id},{alternate.Id});
                DELETE FROM [organization].[Departments] WHERE Id={department.Id};
                COMMIT;
                """, CancellationToken.None);
        }

        ApplicationUser NewUser(string suffix, Guid employeeId) => new()
        {
            UserName = code + suffix,
            EmployeeId = employeeId,
            Email = code + suffix + "@example.test",
            CreatedAt = now,
            MustChangePassword = false
        };

        Task GiveDepartmentGrantAsync(Guid actor) => db.Database.ExecuteSqlAsync($"""
            IF NOT EXISTS (SELECT 1 FROM [identity].[RolePermissions] WHERE RoleId={role.Id})
                INSERT [identity].[RolePermissions](RoleId, PermissionId, Scope)
                SELECT {role.Id}, Id, N'Department' FROM [identity].[Permissions] WHERE [Key]=N'requisitions.approve';
            INSERT [identity].[UserRoles](UserId, RoleId) VALUES ({actor}, {role.Id});
            """, Token);

        async Task<HttpResponseMessage> SubmitWhileBlockedAsync(string sql, string version, Action? beforeCommit = null)
        {
            var connection = db.Database.GetConnectionString() ?? throw new InvalidOperationException("Test connection is missing.");
            await using var locker = new SqlConnection(connection);
            await using var observer = new SqlConnection(connection);
            await locker.OpenAsync(Token);
            await observer.OpenAsync(Token);
            Assert.Equal("VPP_VIBE_TEST_DB", locker.Database);
            await using var query = locker.CreateCommand();
            query.CommandText = "SELECT @@SPID;";
            var session = Convert.ToInt32(await query.ExecuteScalarAsync(Token), CultureInfo.InvariantCulture);
            await using var transaction = (SqlTransaction)await locker.BeginTransactionAsync(Token);
            query.Transaction = transaction;
            query.CommandText = sql;
            query.Parameters.Add("@cycle", SqlDbType.UniqueIdentifier).Value = cycle.Id;
            query.Parameters.Add("@draft", SqlDbType.UniqueIdentifier).Value = requisition.Id;
            query.Parameters.Add("@department", SqlDbType.UniqueIdentifier).Value = department.Id;
            query.Parameters.Add("@manager", SqlDbType.UniqueIdentifier).Value = manager.Id;
            await query.ExecuteNonQueryAsync(Token);

            await using var blocked = observer.CreateCommand();
            blocked.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @session AND wait_type LIKE N'LCK%';";
            blocked.Parameters.Add("@session", SqlDbType.Int).Value = session;
            var pending = SendAsync(rival, HttpMethod.Post, route, request, version, Guid.NewGuid());
            var isBlocked = false;
            try
            {
                for (var attempt = 0; attempt < 100 && !pending.IsCompleted; attempt++)
                {
                    isBlocked = Convert.ToInt32(await blocked.ExecuteScalarAsync(Token), CultureInfo.InvariantCulture) > 0;
                    if (isBlocked) break;
                    await Task.Delay(25, Token);
                }
                beforeCommit?.Invoke();
                await transaction.CommitAsync(Token);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
            var response = await pending;
            if (isBlocked) return response;
            response.Dispose();
            throw new InvalidOperationException("Submission did not wait for the fixture's SQL lock.");
        }
    }

    private sealed class SubmissionClock : TimeProvider
    {
        private long ticks = DateTimeOffset.UtcNow.Ticks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref ticks), TimeSpan.Zero);
        public void Set(DateTimeOffset value) => Interlocked.Exchange(ref ticks, value.UtcTicks);
    }

    private sealed class DuplicateSubmissionEvent(IOutboxWriter inner, Func<bool> duplicate) : IOutboxWriter
    {
        public void Stage<TData>(OutboxEvent message, TData data, CancellationToken cancellationToken) where TData : class
        {
            inner.Stage(message, data, cancellationToken);
            if (duplicate() && message.Type == "requisition.submitted")
                inner.Stage(message, data, cancellationToken);
        }
    }
}
