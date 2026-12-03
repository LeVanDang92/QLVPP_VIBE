using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Contracts.Quotations;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Numbering;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Api.IntegrationTests;

public sealed partial class QuotationSqlTests
{
    private static readonly DateOnly ValidThrough = new(2042, 1, 1);

    [Fact]
    public async Task LifecycleApi_UsesCurrentAuthorizationCanonicalReplayAndContentProtection()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var client = await fixture.LoginAsync(fixture.Buyer);
        using var admin = await fixture.LoginAsync(fixture.Admin);
        using var anonymous = fixture.Client();
        var csrf = await CsrfAsync(client);
        var body = fixture.Body() with { ValidUntil = ValidThrough };
        using var created = await SendAsync(client, HttpMethod.Post, Path, body, csrf, Guid.NewGuid());
        var draft = await ReadAsync(created);
        var key = Guid.NewGuid();
        var submit = $"{Path}/{draft.Id}/submit";
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostActionAsync(anonymous, submit, key, draft.Version, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostActionAsync(admin, submit, key, draft.Version, await CsrfAsync(admin))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostActionAsync(client, submit, key, draft.Version, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostActionAsync(client, submit, key, draft.Version, "invalid-token")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostActionAsync(client, submit, null, draft.Version, csrf)).StatusCode);
        Assert.Equal(428, (int)(await PostActionAsync(client, submit, key, null, csrf)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostActionAsync(client, submit, key, "invalid", csrf)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostActionAsync(client, submit, key, draft.Version, csrf,
            new { status = "Accepted", reason = "Not allowed" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await PostActionAsync(client, $"{Path}/{Guid.NewGuid()}/submit", key, draft.Version, csrf)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await PostActionAsync(client, $"{Path}/{draft.Id}/accept", key, draft.Version, csrf)).StatusCode);

        using var submittedResponse = await PostActionAsync(client, submit, key, draft.Version, csrf, new QuotationActionRequest(" draft reviewed "));
        Assert.Equal(HttpStatusCode.OK, submittedResponse.StatusCode);
        var submitted = await ReadAsync(submittedResponse);
        Assert.Equal("Submitted", submitted.Status);
        Assert.Equal($"\"{submitted.Version}\"", submittedResponse.Headers.ETag?.Tag);
        Assert.NotEqual(draft.Version, submitted.Version);
        Assert.Equal(draft.Items, submitted.Items);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(client, HttpMethod.Put, $"{Path}/{draft.Id}",
            body with { Items = [] }, csrf, version: submitted.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed,
            (await PostActionAsync(client, $"{Path}/{draft.Id}/accept", Guid.NewGuid(), draft.Version, csrf)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await PostActionAsync(client, $"{Path}/{draft.Id}/accept", key, submitted.Version, csrf)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostActionAsync(client, $"{Path}/{draft.Id}/reject",
            Guid.NewGuid(), submitted.Version, csrf, new QuotationActionRequest("   "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostActionAsync(client, $"{Path}/{draft.Id}/reject",
            Guid.NewGuid(), submitted.Version, csrf, new QuotationActionRequest(new string('x', 1001)))).StatusCode);

        using var acceptedResponse = await PostActionAsync(client, $"{Path}/{draft.Id}/accept", Guid.NewGuid(), submitted.Version, csrf);
        Assert.Equal(HttpStatusCode.OK, acceptedResponse.StatusCode);
        var accepted = await ReadAsync(acceptedResponse);
        Assert.Equal("Accepted", accepted.Status);
        Assert.NotEqual(submitted.Version, accepted.Version);
        Assert.Equal(draft.Items, accepted.Items);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(client, HttpMethod.Put, $"{Path}/{draft.Id}",
            body with { Items = [] }, csrf, version: accepted.Version)).StatusCode);
        using var replay = await PostActionAsync(client, submit, key, draft.Version, csrf, new QuotationActionRequest("draft reviewed"));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(submitted.Version, (await ReadAsync(replay)).Version);
        Assert.Equal(HttpStatusCode.Conflict, (await PostActionAsync(client, submit, key, draft.Version, csrf,
            new QuotationActionRequest("different intent"))).StatusCode);

        await using var db = fixture.Db();
        var history = await db.AuditLogs.Where(row => row.ResourceId == draft.Id && row.Action != "quotation.create")
            .ToArrayAsync(Token);
        Assert.Equal(2, history.Length);
        var submittedAudit = Assert.Single(history, row => row.Action == "quotation.submit");
        var acceptedAudit = Assert.Single(history, row => row.Action == "quotation.accept");
        Assert.Equal(("quotation.submit", "draft reviewed", "{\"Status\":\"Draft\"}", "{\"Status\":\"Submitted\"}"),
            (submittedAudit.Action, submittedAudit.Reason, submittedAudit.BeforeJson, submittedAudit.AfterJson));
        Assert.Equal(("{\"Status\":\"Submitted\"}", "{\"Status\":\"Accepted\"}"),
            (acceptedAudit.BeforeJson, acceptedAudit.AfterJson));
        Assert.All(history, row =>
        {
            Assert.Equal(fixture.Buyer.Id, row.ActorId);
            Assert.Equal(Now, row.OccurredAt);
            Assert.NotEmpty(row.CorrelationId);
        });
        Assert.Equal(2, await LifecycleReplayCount(db, fixture.Buyer.Id));

        using (var schema = JsonDocument.Parse(await anonymous.GetStringAsync("/openapi/v1.json", Token)))
            foreach (var action in new[] { "submit", "accept", "reject", "cancel" })
                AssertHeaders(schema.RootElement.GetProperty("paths").GetProperty(Path + "/{id}/" + action).GetProperty("post"),
                    "X-XSRF-TOKEN", "If-Match", "Idempotency-Key");

        using var secondCreated = await SendAsync(client, HttpMethod.Post, Path, body, csrf, Guid.NewGuid());
        var second = await ReadAsync(secondCreated);
        using var secondSubmit = await PostActionAsync(client, $"{Path}/{second.Id}/submit", Guid.NewGuid(), second.Version, csrf);
        var forReject = await ReadAsync(secondSubmit);
        var reason = new string('r', 1000);
        using var rejected = await PostActionAsync(client, $"{Path}/{second.Id}/reject", Guid.NewGuid(), forReject.Version, csrf,
            new QuotationActionRequest($" {reason} "));
        Assert.Equal("Rejected", (await ReadAsync(rejected)).Status);
        Assert.Equal(reason, await db.AuditLogs.Where(row => row.ResourceId == second.Id && row.Action == "quotation.reject")
            .Select(row => row.Reason).SingleAsync(Token));

        using var thirdCreated = await SendAsync(client, HttpMethod.Post, Path, body with { Items = [] }, csrf, Guid.NewGuid());
        var third = await ReadAsync(thirdCreated);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostActionAsync(client, $"{Path}/{third.Id}/cancel",
            Guid.NewGuid(), third.Version, csrf)).StatusCode);
        using var cancelled = await PostActionAsync(client, $"{Path}/{third.Id}/cancel", Guid.NewGuid(), third.Version, csrf,
            new QuotationActionRequest("Cancel empty draft"));
        Assert.Equal("Cancelled", (await ReadAsync(cancelled)).Status);

        await db.Database.ExecuteSqlAsync($"""
            DELETE FROM [identity].[RolePermissions] WHERE RoleId={fixture.BuyerRole}
                AND PermissionId IN (SELECT Id FROM [identity].[Permissions] WHERE [Key]=N'prices.view')
            """, Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostActionAsync(client, submit, key, draft.Version, csrf,
            new QuotationActionRequest("draft reviewed"))).StatusCode);
        using var redacted = JsonDocument.Parse(await client.GetStringAsync($"{Path}/{draft.Id}", Token));
        Assert.False(redacted.RootElement.GetProperty("items")[0].TryGetProperty("unitPrice", out _));
    }

    [Fact]
    public async Task Lifecycle_SubmitAndAcceptRecheckEligibilityAndVietnamDateWithoutCreatingPrice()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var db = fixture.Db();
        var draft = await ReadyDraftAsync(fixture);
        var empty = await ReadyDraftAsync(fixture, lines: []);
        var expired = await ReadyDraftAsync(fixture, validUntil: ValidThrough.AddDays(-1));
        var original = await UnrelatedEffectsAsync(db, fixture.Buyer.Id);
        Assert.Equal("QUOTATION_INCOMPLETE", (await TransitionAsync(fixture, empty, QuotationAction.Submit)).Code);
        Assert.Equal("QUOTATION_EXPIRED", (await TransitionAsync(fixture, expired, QuotationAction.Submit)).Code);
        Assert.Equal(200, (await TransitionAsync(fixture, expired, QuotationAction.Cancel, reason: "Cancelled after expiry")).Status);
        await db.Database.ExecuteSqlAsync($"UPDATE supplier.Suppliers SET IsActive=0 WHERE Id={fixture.Supplier}", Token);
        Assert.Equal("QUOTATION_MASTER_DATA_INELIGIBLE", (await TransitionAsync(fixture, draft, QuotationAction.Submit)).Code);
        await db.Database.ExecuteSqlAsync($"UPDATE supplier.Suppliers SET IsActive=1 WHERE Id={fixture.Supplier}", Token);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.Products SET UnitOfMeasureId={fixture.OtherUnit} WHERE Id={fixture.Product}", Token);
        Assert.Equal("QUOTATION_MASTER_DATA_INELIGIBLE", (await TransitionAsync(fixture, draft, QuotationAction.Submit)).Code);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.Products SET UnitOfMeasureId={fixture.Unit} WHERE Id={fixture.Product}", Token);

        var submitted = Assert.IsType<QuotationData>((await TransitionAsync(fixture, draft, QuotationAction.Submit)).Data);
        var alternate = Assert.IsType<QuotationData>((await TransitionAsync(fixture,
            await ReadyDraftAsync(fixture), QuotationAction.Submit)).Data);
        var nextVietnamDay = new LifecycleClock(new DateTimeOffset(2042, 1, 1, 17, 0, 0, TimeSpan.Zero));
        Assert.Equal("QUOTATION_EXPIRED", (await TransitionAsync(fixture, submitted, QuotationAction.Accept, nextVietnamDay)).Code);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.UnitsOfMeasure SET IsActive=0 WHERE Id={fixture.Unit}", Token);
        Assert.Equal("QUOTATION_MASTER_DATA_INELIGIBLE", (await TransitionAsync(fixture, submitted, QuotationAction.Accept)).Code);
        var rejected = await TransitionAsync(fixture, alternate, QuotationAction.Reject, nextVietnamDay, "Outdated offer");
        Assert.Equal(QuotationStatus.Rejected, Assert.IsType<QuotationData>(rejected.Data).Header.Status);
        await db.Database.ExecuteSqlAsync($"UPDATE catalog.UnitsOfMeasure SET IsActive=1 WHERE Id={fixture.Unit}", Token);
        Assert.Equal(QuotationStatus.Accepted,
            Assert.IsType<QuotationData>((await TransitionAsync(fixture, submitted, QuotationAction.Accept)).Data).Header.Status);
        Assert.Equal(original, await UnrelatedEffectsAsync(db, fixture.Buyer.Id));
    }

    [Theory]
    [InlineData("submit-edit", true)]
    [InlineData("submit-edit", false)]
    [InlineData("accept-reject", true)]
    [InlineData("accept-reject", false)]
    [InlineData("submit-cancel", true)]
    [InlineData("submit-cancel", false)]
    public async Task Lifecycle_CompetingTransactionsWaitForTheSameHeaderAndOnlyOneCommits(string scenario, bool leftWins)
    {
        await using var fixture = await Fixture.CreateAsync();
        var draft = await ReadyDraftAsync(fixture);
        var current = scenario == "accept-reject"
            ? Assert.IsType<QuotationData>((await TransitionAsync(fixture, draft, QuotationAction.Submit)).Data)
            : draft;
        var leftAction = scenario == "accept-reject" ? QuotationAction.Accept : QuotationAction.Submit;
        var rightAction = scenario == "accept-reject" ? QuotationAction.Reject : QuotationAction.Cancel;
        var left = Command(fixture, current, leftAction);
        var right = Command(fixture, current, rightAction, "Competing lifecycle decision");
        var draftEdit = fixture.Command() with
        {
            Id = draft.Header.Id,
            Key = null,
            Version = draft.Header.Version,
            Draft = fixture.Command().Draft with
            {
                ValidUntil = ValidThrough,
                Lines = [new(fixture.Product, Guid.Empty, 2.500m, 5m)]
            }
        };
        var gate = new LifecycleCommitGate();
        await using var winnerDb = fixture.Db(gate);
        await using var rivalDb = fixture.Db();
        await using var observer = fixture.Db();
        var count = await observer.AuditLogs.CountAsync(row => row.ResourceId == draft.Header.Id, Token);
        var replayCount = await LifecycleReplayCount(observer, fixture.Buyer.Id);
        var winning = RunAsync(winnerDb, leftWins);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var rival = RunAsync(rivalDb, !leftWins);
        try
        {
            await ObserveWriteLockAsync(observer, session, rival);
        }
        finally { gate.Resume.TrySetResult(); }
        var won = await winning.WaitAsync(TimeSpan.FromSeconds(15), Token);
        var lost = await rival.WaitAsync(TimeSpan.FromSeconds(15), Token);
        Assert.Equal(200, won.Status);
        Assert.Equal((412, "CONCURRENCY_CONFLICT"), (lost.Status, lost.Code));
        var stored = Assert.IsType<QuotationData>((await Store(observer).FindAsync(fixture.Buyer.Id, draft.Header.Id, Token)).Data);
        var expected = scenario switch
        {
            "accept-reject" => leftWins ? QuotationStatus.Accepted : QuotationStatus.Rejected,
            "submit-cancel" => leftWins ? QuotationStatus.Submitted : QuotationStatus.Cancelled,
            _ => leftWins ? QuotationStatus.Submitted : QuotationStatus.Draft
        };
        Assert.Equal(expected, stored.Header.Status);
        Assert.NotEqual(Convert.ToBase64String(current.Header.Version), Convert.ToBase64String(stored.Header.Version));
        Assert.Equal(draft.Items[0].Id, stored.Items[0].Id);
        Assert.Equal(scenario == "submit-edit" && !leftWins ? 2.500m : 1.125m, stored.Items[0].Quantity);
        Assert.Equal(count + 1, await observer.AuditLogs.CountAsync(row => row.ResourceId == draft.Header.Id, Token));
        Assert.Equal(replayCount + (expected == QuotationStatus.Draft ? 0 : 1), await LifecycleReplayCount(observer, fixture.Buyer.Id));

        Task<QuotationResult> RunAsync(OfficeSupplyDbContext context, bool useLeft) =>
            !useLeft && scenario == "submit-edit"
                ? Store(context).WriteAsync(draftEdit, Token)
                : Store(context).ChangeStateAsync(useLeft ? left : right, Token);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Lifecycle_FailureAfterFlushRollsBackStateAndRequiredSideEffects(int flush)
    {
        await using var fixture = await Fixture.CreateAsync();
        var draft = await ReadyDraftAsync(fixture);
        var submit = Command(fixture, draft, QuotationAction.Submit);
        await using (var failing = fixture.Db(new FailAfterSave(flush)))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Store(failing).ChangeStateAsync(submit, Token));
            Assert.Equal(FailAfterSave.Message, error.Message);
        }
        await using var observer = fixture.Db();
        var unchanged = Assert.IsType<QuotationData>((await Store(observer).FindAsync(fixture.Buyer.Id, draft.Header.Id, Token)).Data);
        Assert.Equal(QuotationStatus.Draft, unchanged.Header.Status);
        Assert.Equal(draft.Header.Version, unchanged.Header.Version);
        Assert.False(await observer.AuditLogs.AnyAsync(row => row.ResourceId == draft.Header.Id && row.Action == "quotation.submit", Token));
        Assert.Equal(0, await LifecycleReplayCount(observer, fixture.Buyer.Id));

        var gate = new LifecycleCommitGate();
        await using var winner = fixture.Db(gate);
        await using var rival = fixture.Db();
        var first = Store(winner).ChangeStateAsync(submit, Token);
        var session = await gate.Session.Task.WaitAsync(TimeSpan.FromSeconds(12), Token);
        var retry = Store(rival).ChangeStateAsync(submit, Token);
        try
        {
            await ObserveWriteLockAsync(observer, session, retry);
        }
        finally { gate.Resume.TrySetResult(); }
        var committed = await first.WaitAsync(TimeSpan.FromSeconds(15), Token);
        var replay = await retry.WaitAsync(TimeSpan.FromSeconds(15), Token);
        Assert.Equal(200, committed.Status);
        Assert.Equal(200, replay.Status);
        Assert.Equal(committed.Data?.Header.Version, replay.Data?.Header.Version);
        Assert.Equal(1, await LifecycleReplayCount(observer, fixture.Buyer.Id));
        Assert.Equal(1, await observer.AuditLogs.CountAsync(row => row.ResourceId == draft.Header.Id && row.Action == "quotation.submit", Token));
    }

    private static async Task<QuotationData> ReadyDraftAsync(Fixture fixture, DateOnly? validUntil = null,
        IReadOnlyList<QuotationLine>? lines = null)
    {
        await using var db = fixture.Db();
        var command = fixture.Command();
        return Assert.IsType<QuotationData>((await Store(db).WriteAsync(command with
        {
            Draft = command.Draft with { ValidUntil = validUntil ?? ValidThrough, Lines = lines ?? command.Draft.Lines }
        }, Token)).Data);
    }

    private static ChangeQuotationState Command(Fixture fixture, QuotationData data, QuotationAction action, string? reason = null) =>
        new(fixture.Buyer.Id, "quotation-lifecycle-fixture", data.Header.Id, Guid.NewGuid(), data.Header.Version, action, reason);

    private static async Task<QuotationResult> TransitionAsync(Fixture fixture, QuotationData data, QuotationAction action,
        TimeProvider? clock = null, string? reason = null)
    {
        await using var db = fixture.Db();
        var store = clock is null ? Store(db) :
            new QuotationStore(db, new PermissionReader(db), new SqlDocumentNumberGenerator(db, clock), new IdempotencyStore(db), clock);
        return await store.ChangeStateAsync(Command(fixture, data, action, reason), Token);
    }

    private static Task<int> LifecycleReplayCount(OfficeSupplyDbContext db, Guid actor) =>
        db.Set<IdempotencyRecord>().CountAsync(row => row.UserId == actor && row.Operation == "quotation.lifecycle", Token);

    private static Task<string> UnrelatedEffectsAsync(OfficeSupplyDbContext db, Guid actor) =>
        db.Database.SqlQuery<string>($"""
            SELECT CONCAT(
                (SELECT WarehouseId,ProductId,OnHand,Reserved,RowVersion FROM inventory.StockBalances ORDER BY WarehouseId,ProductId FOR JSON PATH), N'|',
                (SELECT Id,QuantityDelta FROM inventory.StockMovements ORDER BY Id FOR JSON PATH), N'|',
                (SELECT Id,Quantity,ConsumedQuantity,ReleasedQuantity,RowVersion FROM inventory.StockReservations ORDER BY Id FOR JSON PATH), N'|',
                (SELECT COUNT(*) FROM notification.OutboxMessages WHERE CreatedBy={actor}), N'|',
                CASE WHEN OBJECT_ID(N'supplier.SupplierProductPrices',N'U') IS NULL THEN N'absent' ELSE N'present' END) AS [Value]
            """).SingleAsync(Token);

    private static async Task<HttpResponseMessage> PostActionAsync(HttpClient client, string uri, Guid? key, string? version,
        string? csrf, object? body = null)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, uri);
        if (body is not null) message.Content = JsonContent.Create(body);
        if (key is { } idempotencyKey) message.Headers.Add("Idempotency-Key", idempotencyKey.ToString("D"));
        if (version is not null) message.Headers.Add("If-Match", $"\"{version}\"");
        if (csrf is not null) message.Headers.Add("X-XSRF-TOKEN", csrf);
        return await client.SendAsync(message, Token);
    }

    private static async Task ObserveWriteLockAsync(OfficeSupplyDbContext observer, int blocker, Task rival)
    {
        var limit = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < limit && !rival.IsCompleted)
        {
            if (await observer.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests
                WHERE blocking_session_id={blocker} AND database_id=DB_ID() AND wait_type LIKE N'LCK_M_%'
                """).SingleAsync(Token) > 0)
                return;
            await Task.Delay(30, Token);
        }
        Assert.Fail("SQL Server did not observe a blocked competing quotation write.");
    }

    private sealed class LifecycleClock(DateTimeOffset instant) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => instant;
    }

    private sealed class LifecycleCommitGate : DbTransactionInterceptor
    {
        internal TaskCompletionSource<int> Session { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            var connection = Assert.IsType<SqlConnection>(transaction.Connection);
            if (Session.TrySetResult(connection.ServerProcessId))
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(24), cancellationToken);
            return result;
        }
    }
}
