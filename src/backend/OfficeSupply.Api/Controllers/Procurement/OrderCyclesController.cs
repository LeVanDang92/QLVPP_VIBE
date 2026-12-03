using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.OrderCycles;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Api.Controllers.Procurement;

[ApiController]
[Authorize]
[Route("api/v1/order-cycles")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrderCyclesController(IOrderCycleStore store, OrderCycleHandler handler) : ControllerBase
{
    [Authorize(Policy = OrderCyclePermissions.View)]
    [HttpGet]
    public async Task<ActionResult<OrderCyclePageResponse>> List([FromQuery] OrderCycleListRequest request, CancellationToken token)
    {
        var status = Enum.TryParse<OrderCycleStatus>(request.Status, out var parsed) ? (OrderCycleStatus?)parsed : null;
        var result = await store.ListAsync(new(request.Page, request.PageSize, request.Search?.Trim(), request.Sort, status), token);
        return new OrderCyclePageResponse(result.Items.Select(Map).ToArray(), result.Page, result.PageSize, result.TotalCount);
    }

    [Authorize(Policy = OrderCyclePermissions.View)]
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OrderCycleResponse>> Details(Guid id, CancellationToken token)
    {
        var cycle = await store.FindAsync(id, token);
        if (cycle is null)
        {
            return NotFound();
        }

        Response.Headers.ETag = $"\"{cycle.Version}\"";
        return Map(cycle);
    }

    [Authorize(Policy = OrderCyclePermissions.Manage)]
    [ProducesResponseType<OrderCycleResponse>(StatusCodes.Status201Created)]
    [HttpPost]
    public Task<ActionResult<OrderCycleResponse>> Create(OrderCycleRequest request, CancellationToken token) =>
        ExecuteAsync(OrderCycleAction.Create, null, token, request.Code, request.DeadlineAt);

    [Authorize(Policy = OrderCyclePermissions.Manage)]
    [HttpPut("{id:guid}")]
    public Task<ActionResult<OrderCycleResponse>> Update(Guid id, OrderCycleRequest request, CancellationToken token) =>
        ExecuteAsync(OrderCycleAction.Update, id, token, request.Code, request.DeadlineAt);

    [Authorize(Policy = OrderCyclePermissions.Manage)]
    [HttpPost("{id:guid}/open")]
    public Task<ActionResult<OrderCycleResponse>> Open(Guid id, CancellationToken token) => ExecuteAsync(OrderCycleAction.Open, id, token);

    [Authorize(Policy = OrderCyclePermissions.Manage)]
    [HttpPost("{id:guid}/close")]
    public Task<ActionResult<OrderCycleResponse>> Close(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] OrderCycleCloseRequest? request, CancellationToken token) =>
        ExecuteAsync(OrderCycleAction.Close, id, token, reason: request?.Reason);

    [Authorize(Policy = OrderCyclePermissions.Manage)]
    [HttpPost("{id:guid}/reopen")]
    public Task<ActionResult<OrderCycleResponse>> Reopen(Guid id, OrderCycleDeadlineRequest request, CancellationToken token) =>
        ExecuteAsync(OrderCycleAction.Reopen, id, token, deadline: request.DeadlineAt, reason: request.Reason);

    [Authorize(Policy = OrderCyclePermissions.Manage)]
    [HttpPost("{id:guid}/extend-deadline")]
    public Task<ActionResult<OrderCycleResponse>> ExtendDeadline(Guid id, OrderCycleDeadlineRequest request, CancellationToken token) =>
        ExecuteAsync(OrderCycleAction.ExtendDeadline, id, token, deadline: request.DeadlineAt, reason: request.Reason);

    private async Task<ActionResult<OrderCycleResponse>> ExecuteAsync(OrderCycleAction action, Guid? id, CancellationToken token,
        string? code = null, string? deadline = null, string? reason = null)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
        {
            return Unauthorized();
        }

        byte[]? version = null;
        if (id.HasValue)
        {
            var header = Request.Headers.IfMatch.ToString();
            if (header.Length == 0)
            {
                return Problem(statusCode: 428, title: "An If-Match version is required.");
            }
            if (!MutationHeaders.TryReadVersion(header, out version))
            {
                return InvalidHeader("Provide a single strong cycle ETag.");
            }
        }

        Guid? key = null;
        if (HttpMethods.IsPost(Request.Method))
        {
            if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var parsed))
            {
                return InvalidHeader("An Idempotency-Key UUID is required.");
            }
            key = parsed;
        }

        var result = await handler.ExecuteAsync(action, actor, HttpContext.TraceIdentifier, id, key, version, code, deadline, reason, token);
        if (result.Data is { } cycle)
        {
            Response.Headers.ETag = $"\"{cycle.Version}\"";
            return result.Status == 201 ? CreatedAtAction(nameof(Details), new { id = cycle.Id }, Map(cycle)) : Ok(Map(cycle));
        }

        return result.Code is { } error
            ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = error })
            : StatusCode(result.Status);
    }

    private ObjectResult InvalidHeader(string title) => Problem(statusCode: 400, title: title,
        extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });

    private static OrderCycleResponse Map(OrderCycleData data) =>
        new(data.Id, data.Code, data.DeadlineAt, data.Status.ToString(), data.ReopenedReason,
            data.CreatedAt, data.UpdatedAt, data.Version);
}
