using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Contracts.Quotations;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Api.Controllers.Suppliers;

[ApiController]
[Authorize(Policy = QuotationPermissions.Manage)]
[Route("api/v1/quotations")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class QuotationsController(QuotationHandler handler) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<QuotationPageResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<QuotationPageResponse>> List([FromQuery] QuotationListRequest request, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        if (request.SupplierId == Guid.Empty || request.ProductId == Guid.Empty || request.From >= request.To)
            return Invalid("Supply valid filter identifiers and an increasing validity date range.");
        var status = request.Status is { } value ? Enum.Parse<QuotationStatus>(value) : (QuotationStatus?)null;
        var page = await handler.ListAsync(actor,
            new(request.SupplierId, status, request.ProductId, request.Search?.Trim(), request.From, request.To,
                request.Page, request.PageSize), token);
        return page is null ? StatusCode(403) : new QuotationPageResponse(
            page.Items.Select(Map).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<QuotationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<QuotationResponse>> Details(Guid id, CancellationToken token) =>
        TryReadActor(out var actor) ? Respond(await handler.FindAsync(actor, id, token)) : Unauthorized();

    [Authorize(Policy = QuotationPermissions.ViewPrices)]
    [ProducesResponseType<QuotationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [HttpPost]
    public Task<ActionResult<QuotationResponse>> Create(QuotationDraftRequest request, CancellationToken token) =>
        WriteAsync(null, request, token);

    [Authorize(Policy = QuotationPermissions.ViewPrices)]
    [ProducesResponseType<QuotationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    [HttpPut("{id:guid}")]
    public Task<ActionResult<QuotationResponse>> Update(Guid id, QuotationDraftRequest request, CancellationToken token) =>
        WriteAsync(id, request, token);

    [Authorize(Policy = QuotationPermissions.ViewPrices)]
    [HttpPost("{id:guid}/submit")]
    [ProducesResponseType<QuotationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<QuotationResponse>> Submit(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] QuotationActionRequest? request, CancellationToken token) =>
        ChangeStateAsync(id, QuotationAction.Submit, request?.Reason, token);

    [Authorize(Policy = QuotationPermissions.ViewPrices)]
    [HttpPost("{id:guid}/accept")]
    [ProducesResponseType<QuotationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<QuotationResponse>> Accept(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] QuotationActionRequest? request, CancellationToken token) =>
        ChangeStateAsync(id, QuotationAction.Accept, request?.Reason, token);

    [Authorize(Policy = QuotationPermissions.ViewPrices)]
    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType<QuotationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<QuotationResponse>> Reject(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow), Required] RequiredDecisionReasonRequest request, CancellationToken token) =>
        ChangeStateAsync(id, QuotationAction.Reject, request.Reason, token);

    [Authorize(Policy = QuotationPermissions.ViewPrices)]
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType<QuotationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<QuotationResponse>> Cancel(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow), Required] RequiredDecisionReasonRequest request, CancellationToken token) =>
        ChangeStateAsync(id, QuotationAction.Cancel, request.Reason, token);

    private async Task<ActionResult<QuotationResponse>> ChangeStateAsync(Guid id, QuotationAction action,
        string? reason, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        var header = Request.Headers.IfMatch.ToString();
        if (header.Length == 0) return Problem(statusCode: 428, title: "An If-Match version is required.");
        if (!MutationHeaders.TryReadVersion(header, out var version)) return Invalid("Provide a single strong quotation ETag.");
        if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var key))
            return Invalid("An Idempotency-Key UUID is required.");

        return Respond(await handler.ChangeStateAsync(new(actor, HttpContext.TraceIdentifier, id, key, version, action, reason), token));
    }

    private async Task<ActionResult<QuotationResponse>> WriteAsync(Guid? id, QuotationDraftRequest request, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        byte[]? version = null;
        Guid? key = null;
        if (id is not null)
        {
            var header = Request.Headers.IfMatch.ToString();
            if (header.Length == 0) return Problem(statusCode: 428, title: "An If-Match version is required.");
            if (!MutationHeaders.TryReadVersion(header, out version)) return Invalid("Provide a single strong quotation ETag.");
        }
        else
        {
            if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var parsed))
                return Invalid("An Idempotency-Key UUID is required.");
            key = parsed;
        }

        if (request.ValidUntil is not { } validUntil || request.Items is not { } items)
            return Invalid("Provide a valid date and an item collection.");
        var lines = new List<QuotationLine>(items.Length);
        foreach (var item in items)
        {
            if (item is null || !RequisitionQuantity.TryParse(item.Quantity, out var quantity) ||
                !QuotationDraft.TryParseUnitPrice(item.UnitPrice, out var unitPrice))
                return Invalid("Provide positive quantities with up to three decimals and prices with up to four decimals.");
            lines.Add(new(item.ProductId, Guid.Empty, quantity, unitPrice));
        }

        return Respond(await handler.WriteAsync(new(actor, HttpContext.TraceIdentifier, id, key, version,
            new(request.SupplierId, validUntil, request.Currency, request.Notes, lines)), token));
    }

    private ActionResult<QuotationResponse> Respond(QuotationResult result)
    {
        if (result.Data is not { } data)
            return result.Code is { } code
                ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
                : StatusCode(result.Status);

        var header = Map(data.Header);
        Response.Headers.ETag = $"\"{header.Version}\"";
        var body = new QuotationResponse(header.Id, header.Number, header.SupplierId, header.SupplierCode, header.SupplierName,
            header.Status, header.ValidUntil, header.Currency, header.LineCount, header.CreatedAt, header.UpdatedAt, header.Version, data.Notes,
            data.Items.Select(line => new QuotationItemResponse(line.Id, line.ProductId, line.ProductCode, line.ProductName,
                line.UnitOfMeasureId, line.UnitCode, line.Quantity.ToString("F3", CultureInfo.InvariantCulture),
                line.UnitPrice?.ToString("F4", CultureInfo.InvariantCulture))).ToArray());
        return result.Status == 201 ? CreatedAtAction(nameof(Details), new { id = body.Id }, body) : Ok(body);
    }

    private bool TryReadActor(out Guid actor) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actor);

    private ObjectResult Invalid(string title) =>
        Problem(statusCode: 400, title: title, extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });

    private static QuotationSummaryResponse Map(QuotationSummary row) =>
        new(row.Id, row.Number, row.SupplierId, row.SupplierCode, row.SupplierName, row.Status.ToString(), row.ValidUntil,
            row.Currency, row.LineCount, row.CreatedAt, row.UpdatedAt, Convert.ToBase64String(row.Version));
}
