using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Api.Controllers.Procurement;

[ApiController]
[Authorize]
[Route("api/v1/requisitions")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RequisitionsController(IRequisitionStore store, RequisitionAccess access, RequisitionHandler handler) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<RequisitionPageResponse>> List([FromQuery] RequisitionListRequest request, CancellationToken token)
    {
        if (!TryGetActor(out var actor))
        {
            return Unauthorized();
        }

        if (await access.ResolveReadAsync(actor, token) is not { } scope)
        {
            return Forbid();
        }

        var status = Enum.TryParse<RequisitionStatus>(request.Status, out var parsed) ? (RequisitionStatus?)parsed : null;
        var page = await store.ListAsync(scope, new(request.Page, request.PageSize, request.Sort, request.Search?.Trim(),
            request.CycleId, request.DepartmentId, status, request.Mine ? actor : null, request.AssignedToMe ? actor : null), token);
        return new RequisitionPageResponse(page.Items.Select(MapSummary).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RequisitionResponse>> Details(Guid id, CancellationToken token)
    {
        if (!TryGetActor(out var actor))
        {
            return Unauthorized();
        }

        if (await access.ResolveReadAsync(actor, token) is not { } scope)
        {
            return Forbid();
        }

        var result = await store.FindAsync(scope, id, token);
        if (result is null)
        {
            return NotFound();
        }

        Response.Headers.ETag = $"\"{result.Header.Version}\"";
        return Map(result);
    }

    [Authorize(Policy = RequisitionPermissions.Create)]
    [HttpPost]
    [ProducesResponseType<RequisitionResponse>(StatusCodes.Status201Created)]
    public Task<ActionResult<RequisitionResponse>> Create(CreateRequisitionRequest request, CancellationToken token) =>
        ExecuteAsync(null, request.CycleId, request.DepartmentId, request.Notes, request.Items, token);

    [Authorize(Policy = RequisitionPermissions.Edit)]
    [HttpPut("{id:guid}")]
    public Task<ActionResult<RequisitionResponse>> Update(Guid id, UpdateRequisitionRequest request, CancellationToken token) =>
        ExecuteAsync(id, null, null, request.Notes, request.Items, token);

    [Authorize(Policy = RequisitionPermissions.Submit)]
    [HttpPost("{id:guid}/submit")]
    [ProducesResponseType<RequisitionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<RequisitionResponse>> Submit(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SubmitRequisitionRequest? request, CancellationToken token) =>
        WorkflowAsync(id, null, request?.Reason, token);

    [Authorize(Policy = RequisitionPermissions.Edit)]
    [HttpPost("{id:guid}/edit-returned")]
    [ProducesResponseType<RequisitionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<RequisitionResponse>> EditReturned(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EditReturnedRequest? request, CancellationToken token) =>
        WorkflowAsync(id, null, request?.Reason, token, RequisitionOwnerOperation.EditReturned);

    [Authorize(Policy = RequisitionPermissions.Cancel)]
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType<RequisitionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<RequisitionResponse>> Cancel(Guid id, RequiredDecisionReasonRequest request, CancellationToken token) =>
        WorkflowAsync(id, null, request.Reason, token, RequisitionOwnerOperation.Cancel);

    [Authorize(Policy = RequisitionPermissions.Approve)]
    [HttpPost("{id:guid}/approve")]
    public Task<ActionResult<RequisitionResponse>> Approve(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DecideRequisitionRequest? request, CancellationToken token) =>
        WorkflowAsync(id, ApprovalDecision.Approve, request?.Reason, token);

    [Authorize(Policy = RequisitionPermissions.Approve)]
    [HttpPost("{id:guid}/reject")]
    public Task<ActionResult<RequisitionResponse>> Reject(Guid id, RequiredDecisionReasonRequest request, CancellationToken token) =>
        WorkflowAsync(id, ApprovalDecision.Reject, request.Reason, token);

    [Authorize(Policy = RequisitionPermissions.Approve)]
    [HttpPost("{id:guid}/return")]
    public Task<ActionResult<RequisitionResponse>> Return(Guid id, RequiredDecisionReasonRequest request, CancellationToken token) =>
        WorkflowAsync(id, ApprovalDecision.Return, request.Reason, token);

    private async Task<ActionResult<RequisitionResponse>> WorkflowAsync(Guid id, ApprovalDecision? decision, string? reason,
        CancellationToken token, RequisitionOwnerOperation ownerOperation = RequisitionOwnerOperation.Submit)
    {
        if (!TryGetActor(out var actor)) return Unauthorized();
        var header = Request.Headers.IfMatch.ToString();
        if (header.Length == 0) return Problem(statusCode: 428, title: "An If-Match version is required.");
        if (!MutationHeaders.TryReadVersion(header, out var version)) return Invalid("Provide one strong requisition ETag.");
        if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var key))
            return Invalid("An Idempotency-Key UUID is required.");

        var result = decision is { } action
            ? await handler.DecideAsync(new(actor, HttpContext.TraceIdentifier, id, key, version, action, reason), token)
            : await handler.ChangeSubmissionAsync(new(actor, HttpContext.TraceIdentifier, id, key, version, reason, ownerOperation), token);
        return MutationResponse(result);
    }

    private async Task<ActionResult<RequisitionResponse>> ExecuteAsync(Guid? id, Guid? cycleId, Guid? departmentId,
        string? notes, RequisitionLineRequest?[]? items, CancellationToken token)
    {
        if (!TryGetActor(out var actor)) return Unauthorized();
        Guid? key = null;
        byte[]? version = null;
        if (id.HasValue)
        {
            var header = Request.Headers.IfMatch.ToString();
            if (header.Length == 0) return Problem(statusCode: 428, title: "An If-Match version is required.");
            if (!MutationHeaders.TryReadVersion(header, out version)) return Invalid("Provide one strong requisition ETag.");
        }
        else
        {
            if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var parsed))
                return Invalid("An Idempotency-Key UUID is required.");
            key = parsed;
        }

        var result = await handler.ExecuteAsync(actor, HttpContext.TraceIdentifier, id, cycleId, departmentId, key, version, notes,
            items?.Select(item => item is null ? null : new RequisitionLineInput(item.ProductId, item.Quantity, item.Reason)).ToArray(), token);
        return MutationResponse(result);
    }

    private ActionResult<RequisitionResponse> MutationResponse(RequisitionResult result)
    {
        if (result.Data is { } saved)
        {
            Response.Headers.ETag = $"\"{saved.Header.Version}\"";
            return result.Status == 201 ? CreatedAtAction(nameof(Details), new { id = saved.Header.Id }, Map(saved)) : Ok(Map(saved));
        }

        return result.Code is { } code ? Problem(statusCode: result.Status, detail: result.Detail,
            extensions: new Dictionary<string, object?> { ["code"] = code }) : StatusCode(result.Status);
    }

    private ObjectResult Invalid(string title) => Problem(statusCode: 400, title: title,
        extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });

    private bool TryGetActor(out Guid actor) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actor);

    private static RequisitionSummaryResponse MapSummary(RequisitionData header) => new(header.Id, header.Number, header.CycleId,
        header.DepartmentId, header.RequestedBy, header.Status.ToString(), header.AssignedApproverId, header.SubmittedAt,
        header.CreatedAt, header.UpdatedAt, header.Version, header.CycleCode, header.DepartmentCode, header.DepartmentName);

    private static RequisitionResponse Map(RequisitionDetail detail)
    {
        var header = detail.Header;
        var items = detail.Items.Select(item => new RequisitionItemResponse(item.Id, item.ProductId,
            item.Quantity.ToString("F3", CultureInfo.InvariantCulture), item.Reason, item.ProductCode, item.ProductName,
            item.UnitOfMeasureId, item.UnitCode, item.UnitName, item.CanChangeLine)).ToArray();
        var history = (detail.ApprovalHistory ?? []).Select(entry => new ApprovalHistoryResponse(entry.ActorId,
            entry.FromStatus.ToString(), entry.ToStatus.ToString(), entry.Reason, entry.OccurredAt)).ToArray();
        return new(header.Id, header.Number, header.CycleId, header.DepartmentId, header.RequestedBy, header.Status.ToString(),
            header.AssignedApproverId, header.SubmittedAt, header.CreatedAt, header.UpdatedAt, header.Version,
            header.CycleCode, header.DepartmentCode, header.DepartmentName, detail.Notes, items, history);
    }
}
