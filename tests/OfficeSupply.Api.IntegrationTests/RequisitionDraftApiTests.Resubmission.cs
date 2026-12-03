using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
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

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class RequisitionDraftApiTests
{
    [Fact]
    public async Task Resubmission_RealSqlPreservesRepeatedHistoryAndUsesCurrentCycleAndApprover()
    {
        var clock = new SubmissionClock();
        var failure = new EditReturnedReplayFailure();
        using var original = CreateHost();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddDbContext<OfficeSupplyDbContext>(options => options.AddInterceptors(failure));
        }));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var now = clock.GetUtcNow();
        var code = $"S37-{Guid.NewGuid():N}";
        var password = Guid.NewGuid().ToString("N");
        var role = new ApplicationRole { Name = code, CreatedAt = now };
        var department = new Department(code, "Correction fixture", now, null);
        var requesterEmployee = EmployeeFor("-O");
        var firstEmployee = EmployeeFor("-A");
        var secondEmployee = EmployeeFor("-B");
        var owner = UserFor("-Owner", requesterEmployee.Id);
        var firstManager = UserFor("-First", firstEmployee.Id);
        var secondManager = UserFor("-Second", secondEmployee.Id);
        var purchasing = UserFor("-Purchasing", null);
        var category = new Category(code, "Correction category", now, owner.Id);
        var unit = new UnitOfMeasure(code, "Box", now, owner.Id);
        var product = new Product(new(code, "Pens", category.Id, unit.Id, null, 0), now, owner.Id);
        var month = await FindPeriodAsync(db);
        var period = month.ToString("yyyyMM", CultureInfo.InvariantCulture);
        var cycle = new OrderCycle(month.ToString("yyyy-MM", CultureInfo.InvariantCulture), now.AddMinutes(2), now, owner.Id);
        cycle.Open(now, owner.Id);
        using var requester = Client(factory);
        using var otherSession = Client(factory);
        using var approverA = Client(factory);
        using var approverB = Client(factory);
        using var purchasingClient = Client(factory);
        try
        {
            db.AddRange(department, requesterEmployee, firstEmployee, secondEmployee, category, unit, product, cycle);
            await db.SaveChangesAsync(Token);
            Assert.True((await roles.CreateAsync(role)).Succeeded);
            foreach (var (user, initialRole) in new[] { (owner, "DepartmentStaff"), (firstManager, "DepartmentManager"),
                         (secondManager, "DepartmentManager"), (purchasing, "PurchasingStaff") })
            {
                Assert.True((await users.CreateAsync(user, password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(user, initialRole)).Succeeded);
            }
            await db.Database.ExecuteSqlAsync($"""
                INSERT [identity].[RolePermissions](RoleId,PermissionId,Scope)
                SELECT {role.Id},Id,N'Department' FROM [identity].[Permissions] WHERE [Key]=N'requisitions.approve';
                INSERT [identity].[UserRoles](UserId,RoleId) VALUES ({firstManager.Id},{role.Id}),({secondManager.Id},{role.Id});
                INSERT [organization].[DepartmentManagers](DepartmentId,UserId) VALUES ({department.Id},{firstManager.Id});
                """, Token);
            foreach (var (client, account) in new[] { (requester, owner), (otherSession, owner), (approverA, firstManager),
                         (approverB, secondManager), (purchasingClient, purchasing) })
            {
                using var login = await SendAsync(client, HttpMethod.Post, "/api/v1/auth/login", new LoginRequest(account.UserName ?? "", password));
                Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            }

            var create = new CreateRequisitionRequest(cycle.Id, department.Id, "Fixture", [new(product.Id, "2.250", null)]);
            using var created = await SendAsync(requester, HttpMethod.Post, Route, create, key: Guid.NewGuid());
            var draft = await ReadAsync(created, HttpStatusCode.Created);
            var firstSubmitKey = Guid.NewGuid();
            using var firstSubmit = await SubmitAsync(requester, draft, firstSubmitKey);
            var firstPending = await ReadAsync(firstSubmit, HttpStatusCode.OK);
            var itemId = Assert.Single(firstPending.Items).Id;
            Assert.Equal(firstManager.Id, firstPending.AssignedApproverId);
            using (var wrongState = await EditReturnedAsync(requester, firstPending, Guid.NewGuid()))
                await ProblemAsync(wrongState, HttpStatusCode.Conflict, "INVALID_STATE");
            AdvanceClock();
            var firstReturnKey = Guid.NewGuid();
            using var firstReturn = await DecideAsync(approverA, firstPending, "return", "Vòng một", firstReturnKey);
            var returned = await ReadAsync(firstReturn, HttpStatusCode.OK);
            using (var wrongOwner = await EditReturnedAsync(approverA, returned, Guid.NewGuid()))
                Assert.Equal(HttpStatusCode.NotFound, wrongOwner.StatusCode);
            using (var wrongStatus = await SubmitAsync(requester, returned, Guid.NewGuid()))
                await ProblemAsync(wrongStatus, HttpStatusCode.Conflict, "INVALID_STATE");
            await VerifySlotAsync();

            using (var waited = await DuringCycleWriteAsync(
                "SELECT Id FROM [procurement].[OrderCycles] WITH (UPDLOCK,ROWLOCK,INDEX(PK_OrderCycles)) WHERE Id=@id;",
                () => EditReturnedAsync(otherSession, returned, Guid.NewGuid()), () => clock.Set(cycle.DeadlineAt)))
                await ProblemAsync(waited, HttpStatusCode.Conflict, "DEADLINE_EXCEEDED");
            using (var closed = await DuringCycleWriteAsync(
                "UPDATE [procurement].[OrderCycles] SET Status=N'Closed' WHERE Id=@id;",
                () => EditReturnedAsync(otherSession, returned, Guid.NewGuid())))
                await ProblemAsync(closed, HttpStatusCode.Conflict, "INVALID_STATE");
            Assert.Equal("Vòng một", (await CurrentAsync()).ApprovalHistory[^1].Reason);
            await ChangeCycleAsync("reopen", clock.GetUtcNow().AddMinutes(2));

            var firstEditKey = Guid.NewGuid();
            failure.Enabled = true;
            using (var failed = await EditReturnedAsync(requester, returned, firstEditKey, "  mở để sửa  "))
                Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            failure.Enabled = false;
            Assert.Equal(returned.Version, (await CurrentAsync()).Version);
            Assert.Equal(2, (await CurrentAsync()).ApprovalHistory.Count);
            Assert.False(await db.AuditLogs.AnyAsync(row => row.Action == "requisitions.edit-returned" && row.ResourceId == draft.Id, Token));
            Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(row => row.Key == firstEditKey.ToString() && row.UserId == owner.Id, Token));

            var competingEdits = await Task.WhenAll(EditReturnedAsync(requester, returned, firstEditKey, "  mở để sửa  "),
                EditReturnedAsync(otherSession, returned, Guid.NewGuid(), "mở để sửa"));
            using var winningEdit = Assert.Single(competingEdits, value => value.StatusCode == HttpStatusCode.OK);
            using var losingEdit = Assert.Single(competingEdits, value => value.StatusCode == HttpStatusCode.PreconditionFailed);
            var opened = await ReadAsync(winningEdit, HttpStatusCode.OK);
            Assert.Equal("Draft", opened.Status);
            Assert.Null(opened.AssignedApproverId);
            Assert.Null(opened.SubmittedAt);
            Assert.Equal(itemId, Assert.Single(opened.Items).Id);
            Assert.Equal("2.250", Assert.Single(opened.Items).Quantity);
            Assert.Equal(new[] { "PendingApproval", "Returned", "Draft" }, opened.ApprovalHistory.Select(entry => entry.ToStatus));
            Assert.Equal("mở để sửa", opened.ApprovalHistory[^1].Reason);
            Assert.Equal(3, (await CurrentAsync()).ApprovalHistory.Count);
            await VerifySlotAsync();
            var editRecord = await db.Set<IdempotencyRecord>().SingleAsync(row => row.ResourceId == draft.Id &&
                row.Operation == "requisitions.edit-returned", Token);

            var corrected = await UpdateQuantityAsync(opened, "4.375");
            using (var stale = await SubmitAsync(requester, opened, Guid.NewGuid()))
                await ProblemAsync(stale, HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");

            await SetManagersAsync();
            using (var none = await SubmitAsync(requester, corrected, Guid.NewGuid()))
                await ProblemAsync(none, HttpStatusCode.Conflict, "NO_ELIGIBLE_APPROVER");
            await SetManagersAsync(firstManager.Id, secondManager.Id);
            using (var many = await SubmitAsync(requester, corrected, Guid.NewGuid()))
                await ProblemAsync(many, HttpStatusCode.Conflict, "AMBIGUOUS_APPROVER");
            await SetManagersAsync(secondManager.Id);

            var newDeadline = clock.GetUtcNow().AddMinutes(2);
            clock.Set(newDeadline);
            using (var late = await SubmitAsync(requester, corrected, Guid.NewGuid()))
                await ProblemAsync(late, HttpStatusCode.Conflict, "DEADLINE_EXCEEDED");
            await ChangeCycleAsync("extend-deadline", newDeadline.AddMinutes(2));
            clock.Set(newDeadline.AddMinutes(2));
            Task<HttpResponseMessage>? simultaneousSubmit = null;
            using var releasingSubmit = await DuringCycleWriteAsync(
                "UPDATE [procurement].[OrderCycles] SET DeadlineAt=DATEADD(minute,2,DeadlineAt) WHERE Id=@id;",
                () =>
                {
                    simultaneousSubmit = SubmitAsync(otherSession, corrected, Guid.NewGuid());
                    return SubmitAsync(requester, corrected, Guid.NewGuid());
                });
            using var remainingSubmit = await (simultaneousSubmit ?? throw new InvalidOperationException("Competing submit did not start."));
            var submissions = new[] { releasingSubmit, remainingSubmit };
            var winningSubmit = Assert.Single(submissions, value => value.StatusCode == HttpStatusCode.OK);
            Assert.Single(submissions, value => value.StatusCode == HttpStatusCode.PreconditionFailed);
            var secondPending = await ReadAsync(winningSubmit, HttpStatusCode.OK);
            Assert.Equal(secondManager.Id, secondPending.AssignedApproverId);
            Assert.Equal(itemId, Assert.Single(secondPending.Items).Id);
            Assert.Equal("4.375", Assert.Single(secondPending.Items).Quantity);
            Assert.False(Assert.Single(secondPending.Items).CanChangeLine);
            using (var old = await SubmitAsync(requester, draft, firstSubmitKey))
                Assert.Equal(firstPending.Version, (await ReadAsync(old, HttpStatusCode.OK)).Version);
            using (var old = await EditReturnedAsync(requester, returned, Guid.Parse(editRecord.Key), "mở để sửa"))
                Assert.Equal(opened.Version, (await ReadAsync(old, HttpStatusCode.OK)).Version);
            Assert.Equal(secondPending.Version, (await CurrentAsync()).Version);

            AdvanceClock();
            using var secondReturn = await DecideAsync(approverB, secondPending, "return", "Vòng hai", Guid.NewGuid());
            var returnedAgain = await ReadAsync(secondReturn, HttpStatusCode.OK);
            AdvanceClock();
            var reopenAndSubmit = await Task.WhenAll(
                SendAsync(requester, HttpMethod.Post, Action(returnedAgain, "edit-returned"),
                    null, returnedAgain.Version, Guid.NewGuid()),
                SubmitAsync(otherSession, returnedAgain, Guid.NewGuid()));
            using var nextDraft = reopenAndSubmit[0];
            using var prematureSubmit = reopenAndSubmit[1];
            if (prematureSubmit.StatusCode == HttpStatusCode.Conflict)
                await ProblemAsync(prematureSubmit, HttpStatusCode.Conflict, "INVALID_STATE");
            else
                await ProblemAsync(prematureSubmit, HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");
            var reopenedAgain = await ReadAsync(nextDraft, HttpStatusCode.OK);
            Assert.Equal("Draft", (await CurrentAsync()).Status);
            Assert.Equal(6, reopenedAgain.ApprovalHistory.Count);
            var finalDraft = await UpdateQuantityAsync(reopenedAgain, "5.625");
            await SetManagersAsync(firstManager.Id);
            AdvanceClock();
            using var finalSubmit = await SubmitAsync(requester, finalDraft, Guid.NewGuid());
            var current = await ReadAsync(finalSubmit, HttpStatusCode.OK);
            Assert.Equal(firstManager.Id, current.AssignedApproverId);
            Assert.Equal(draft.Id, current.Id);
            Assert.Equal(draft.Number, current.Number);
            Assert.Equal(itemId, Assert.Single(current.Items).Id);
            Assert.Equal("5.625", Assert.Single(current.Items).Quantity);
            Assert.Equal("PendingApproval", current.Status);
            using (var stale = await DecideAsync(approverA, firstPending, "approve", null, Guid.NewGuid()))
                await ProblemAsync(stale, HttpStatusCode.PreconditionFailed, "CONCURRENCY_CONFLICT");
            using (var replayReturn = await DecideAsync(approverA, firstPending, "return", "Vòng một", firstReturnKey))
                Assert.Equal(returned.Version, (await ReadAsync(replayReturn, HttpStatusCode.OK)).Version);
            await VerifySlotAsync();

            var history = await db.Set<ApprovalAction>().AsNoTracking().Where(row => row.RequisitionId == draft.Id)
                .OrderBy(row => row.OccurredAt).ThenBy(row => row.Id).ToArrayAsync(Token);
            Assert.Equal(new[] { "PendingApproval", "Returned", "Draft", "PendingApproval", "Returned", "Draft", "PendingApproval" },
                history.Select(entry => entry.ToStatus.ToString()));
            Assert.Equal(firstManager.Id, history[1].ActorId);
            Assert.Equal("Vòng một", history[1].Reason);
            Assert.Equal(secondManager.Id, history[4].ActorId);
            Assert.Equal("Vòng hai", history[4].Reason);
            var eventKeys = await db.Set<OutboxMessage>().AsNoTracking()
                .Where(row => row.CreatedBy == owner.Id || row.CreatedBy == firstManager.Id || row.CreatedBy == secondManager.Id)
                .Select(row => row.EventKey).ToArrayAsync(Token);
            Assert.Equal(new[] {
                $"requisition.submitted:{history[0].Id:N}:{firstManager.Id:N}",
                $"requisition.returned:{history[1].Id:N}:{owner.Id:N}",
                $"requisition.submitted:{history[3].Id:N}:{secondManager.Id:N}",
                $"requisition.returned:{history[4].Id:N}:{owner.Id:N}",
                $"requisition.submitted:{history[6].Id:N}:{firstManager.Id:N}"
            }.Order(StringComparer.Ordinal), eventKeys.Order(StringComparer.Ordinal));
            Assert.Equal(1L, await db.Set<DocumentCounter>().Where(row => row.DocumentType == "REQ" && row.Period == period)
                .Select(row => row.LastNumber).SingleAsync(Token));

            await db.Database.ExecuteSqlAsync($"UPDATE [identity].[Users] SET EmployeeId=NULL WHERE Id={owner.Id};", Token);
            using (var denied = await SubmitAsync(requester, draft, firstSubmitKey))
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using (var denied = await EditReturnedAsync(requester, returned, Guid.Parse(editRecord.Key), "mở để sửa"))
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

            async Task<RequisitionResponse> CurrentAsync()
            {
                using var response = await requester.GetAsync($"{Route}/{draft.Id}", Token);
                return await ReadAsync(response, HttpStatusCode.OK);
            }

            async Task VerifySlotAsync()
            {
                using var competing = await SendAsync(requester, HttpMethod.Post, Route, create, key: Guid.NewGuid());
                await ProblemAsync(competing, HttpStatusCode.Conflict, "ACTIVE_REQUISITION_EXISTS");
            }

            async Task<RequisitionResponse> UpdateQuantityAsync(RequisitionResponse item, string quantity)
            {
                using var response = await SendAsync(requester, HttpMethod.Put, $"{Route}/{item.Id}",
                    new UpdateRequisitionRequest(item.Notes, [new(product.Id, quantity, null)]), item.Version);
                return await ReadAsync(response, HttpStatusCode.OK);
            }
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"""
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE h FROM [procurement].[ApprovalActions] h JOIN [procurement].[Requisitions] r ON h.RequisitionId=r.Id WHERE r.CycleId={cycle.Id};
                DELETE i FROM [procurement].[RequisitionItems] i JOIN [procurement].[Requisitions] r ON i.RequisitionId=r.Id WHERE r.CycleId={cycle.Id};
                DELETE FROM [procurement].[Requisitions] WHERE CycleId={cycle.Id};
                DELETE FROM [procurement].[OrderCycles] WHERE Id={cycle.Id};
                DELETE FROM [system].[DocumentCounters] WHERE DocumentType=N'REQ' AND Period={period};
                DELETE FROM [notification].[OutboxMessages] WHERE CreatedBy IN ({owner.Id},{firstManager.Id},{secondManager.Id},{purchasing.Id});
                DELETE FROM [system].[AuditLogs] WHERE ActorId IN ({owner.Id},{firstManager.Id},{secondManager.Id},{purchasing.Id});
                DELETE FROM [system].[IdempotencyRecords] WHERE UserId IN ({owner.Id},{firstManager.Id},{secondManager.Id},{purchasing.Id});
                DELETE FROM [identity].[UserSessions] WHERE UserId IN ({owner.Id},{firstManager.Id},{secondManager.Id},{purchasing.Id});
                DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId={department.Id};
                DELETE FROM [identity].[Users] WHERE Id IN ({owner.Id},{firstManager.Id},{secondManager.Id},{purchasing.Id});
                DELETE FROM [identity].[RolePermissions] WHERE RoleId={role.Id};
                DELETE FROM [identity].[Roles] WHERE Id={role.Id};
                DELETE FROM [catalog].[Products] WHERE Id={product.Id};
                DELETE FROM [catalog].[Categories] WHERE Id={category.Id};
                DELETE FROM [catalog].[UnitsOfMeasure] WHERE Id={unit.Id};
                DELETE FROM [organization].[Employees] WHERE Id IN ({requesterEmployee.Id},{firstEmployee.Id},{secondEmployee.Id});
                DELETE FROM [organization].[Departments] WHERE Id={department.Id};
                COMMIT;
                """, CancellationToken.None);
        }

        Employee EmployeeFor(string postfix) => new(code + postfix, "Correction fixture", code + postfix + "@example.test", department, now, null);
        void AdvanceClock() => clock.Set(clock.GetUtcNow().AddTicks(1));
        ApplicationUser UserFor(string postfix, Guid? employee) => new()
        {
            UserName = code + postfix,
            Email = code + postfix + "@example.test",
            EmployeeId = employee,
            CreatedAt = now,
            MustChangePassword = false
        };

        async Task SetManagersAsync(params Guid[] managers)
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM [organization].[DepartmentManagers] WHERE DepartmentId={department.Id};", Token);
            foreach (var manager in managers)
                await db.Database.ExecuteSqlAsync($"""
                    INSERT [organization].[DepartmentManagers](DepartmentId,UserId) VALUES ({department.Id},{manager});
                    """, Token);
        }

        async Task ChangeCycleAsync(string action, DateTimeOffset deadline)
        {
            var path = $"/api/v1/order-cycles/{cycle.Id}";
            var current = Assert.IsType<OrderCycleResponse>(await purchasingClient.GetFromJsonAsync<OrderCycleResponse>(path, Token));
            using var response = await SendAsync(purchasingClient, HttpMethod.Post, $"{path}/{action}",
                new OrderCycleDeadlineRequest(deadline.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), "Correction fixture"),
                current.Version, Guid.NewGuid());
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        async Task<HttpResponseMessage> DuringCycleWriteAsync(string sql, Func<Task<HttpResponseMessage>> start, System.Action? beforeCommit = null)
        {
            var connection = db.Database.GetConnectionString() ?? throw new InvalidOperationException("Test connection missing.");
            await using var locker = new SqlConnection(connection);
            await using var observer = new SqlConnection(connection);
            await locker.OpenAsync(Token);
            await observer.OpenAsync(Token);
            Assert.Equal("VPP_VIBE_TEST_DB", locker.Database);
            await using var transaction = (SqlTransaction)await locker.BeginTransactionAsync(Token);
            await using var command = locker.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = cycle.Id;
            await command.ExecuteNonQueryAsync(Token);
            var pending = start();
            await using var blocked = observer.CreateCommand();
            blocked.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id=@session AND wait_type LIKE N'LCK%';";
            blocked.Parameters.Add("@session", SqlDbType.Int).Value = locker.ServerProcessId;
            var waited = false;
            for (var attempt = 0; attempt < 120 && !pending.IsCompleted; attempt++)
            {
                waited = Convert.ToInt32(await blocked.ExecuteScalarAsync(Token), CultureInfo.InvariantCulture) > 0;
                if (waited) break;
                await Task.Delay(25, Token);
            }
            beforeCommit?.Invoke();
            await transaction.CommitAsync(Token);
            var response = await pending;
            if (waited) return response;
            response.Dispose();
            throw new InvalidOperationException("The request did not wait for the competing cycle writer.");
        }
    }

    private static Task<HttpResponseMessage> EditReturnedAsync(HttpClient client, RequisitionResponse document, Guid key, string? reason = null) =>
        SendAsync(client, HttpMethod.Post, Action(document, "edit-returned"), new EditReturnedRequest(reason), document.Version, key);

    private static Task<HttpResponseMessage> SubmitAsync(HttpClient client, RequisitionResponse document, Guid key) =>
        SendAsync(client, HttpMethod.Post, Action(document, "submit"), new SubmitRequisitionRequest(null), document.Version, key);

    private sealed class EditReturnedReplayFailure : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context?.ChangeTracker.Entries<IdempotencyRecord>().Any(entry =>
                    entry.State == EntityState.Added && entry.Entity.Operation == "requisitions.edit-returned") == true)
                throw new InvalidOperationException("Fixture failure before writing the correction replay record.");

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
