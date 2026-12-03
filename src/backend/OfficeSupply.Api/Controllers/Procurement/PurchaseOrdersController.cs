using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Contracts.Procurement;
using OfficeSupply.Contracts.PurchaseOrders;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Api.Controllers.Procurement;

[ApiController]
[Authorize]
[Route("api/v1/purchase-orders")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class PurchaseOrdersController(PurchaseOrderHandler handler) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PurchaseOrderPageResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PurchaseOrderPageResponse>> List([FromQuery] PurchaseOrderListRequest request, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        if (request.SupplierId == Guid.Empty || request.WarehouseId == Guid.Empty || request.ProductId == Guid.Empty || request.From >= request.To)
            return Error(new(400, "VALIDATION_FAILED"));
        var status = request.Status is { } value ? Enum.Parse<PurchaseOrderStatus>(value) : (PurchaseOrderStatus?)null;
        var result = await handler.ListAsync(actor, new(request.SupplierId, request.WarehouseId, request.ProductId, status,
            request.From, request.To, request.Search?.Trim(), request.Page, request.PageSize), token);
        return result.Page is { } page
            ? new PurchaseOrderPageResponse(page.Items.Select(Map).ToArray(), page.Page, page.PageSize, page.TotalCount)
            : Error(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<PurchaseOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PurchaseOrderResponse>> Details(Guid id, CancellationToken token) =>
        TryReadActor(out var actor) ? Respond(await handler.FindAsync(actor, id, token)) : Unauthorized();

    [HttpGet("{id:guid}/vendor-list")]
    [Authorize(Policy = PurchaseOrderPermissions.Manage)]
    [Authorize(Policy = SupplierPricePermissions.View)]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> VendorList(Guid id, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        var result = await handler.ReadVendorOrderAsync(actor, id, token);
        if (result.Order is not { } order) return Error(new(result.Status, result.Code));

        var file = VendorOrderCsv.Create(order, token);
        return file.Content is { } bytes
            ? File(bytes, VendorOrderCsv.ContentType, VendorOrderCsv.FileName(order.Number))
            : Error(new(409, file.Code));
    }

    [HttpPost]
    [Authorize(Policy = PurchaseOrderPermissions.Manage)]
    [Authorize(Policy = SupplierPricePermissions.View)]
    [ProducesResponseType<PurchaseOrderResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<PurchaseOrderResponse>> Create(PurchaseOrderDraftRequest request, CancellationToken token) =>
        WriteAsync(null, request, token);

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PurchaseOrderPermissions.Manage)]
    [Authorize(Policy = SupplierPricePermissions.View)]
    [ProducesResponseType<PurchaseOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<PurchaseOrderResponse>> Update(Guid id, PurchaseOrderDraftRequest request, CancellationToken token) =>
        WriteAsync(id, request, token);

    [HttpPost("{id:guid}/confirm")]
    [Authorize(Policy = PurchaseOrderPermissions.Manage)]
    [Authorize(Policy = SupplierPricePermissions.View)]
    [ProducesResponseType<PurchaseOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<PurchaseOrderResponse>> Confirm(Guid id, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        var header = Request.Headers.IfMatch.ToString();
        if (header.Length == 0) return Error(new(428, "PRECONDITION_REQUIRED"));
        if (HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true ||
            !MutationHeaders.TryReadVersion(header, out var version) ||
            !MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var key))
            return Error(new(400, "VALIDATION_FAILED"));

        return Respond(await handler.ConfirmAsync(new(actor, HttpContext.TraceIdentifier, id, key, version), token));
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = PurchaseOrderPermissions.Manage)]
    [ProducesResponseType<PurchaseOrderResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<PurchaseOrderResponse>> Cancel(Guid id, RequiredDecisionReasonRequest request, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        var header = Request.Headers.IfMatch.ToString();
        if (header.Length == 0) return Error(new(428, "PRECONDITION_REQUIRED"));
        if (!MutationHeaders.TryReadVersion(header, out var version) ||
            !MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var key))
            return Error(new(400, "VALIDATION_FAILED"));

        return Respond(await handler.CancelAsync(new(actor, HttpContext.TraceIdentifier, id, key, version, request.Reason), token));
    }

    private async Task<ActionResult<PurchaseOrderResponse>> WriteAsync(Guid? id, PurchaseOrderDraftRequest request, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        byte[]? version = null;
        Guid? key = null;
        if (id.HasValue)
        {
            var header = Request.Headers.IfMatch.ToString();
            if (header.Length == 0) return Error(new(428, "PRECONDITION_REQUIRED"));
            if (!MutationHeaders.TryReadVersion(header, out version)) return Error(new(400, "VALIDATION_FAILED"));
        }
        else
        {
            if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var parsed))
                return Error(new(400, "VALIDATION_FAILED"));
            key = parsed;
        }

        if (request.Items is not { } items) return Error(new(400, "VALIDATION_FAILED"));
        var lines = new List<PurchaseOrderDraftLine>(items.Length);
        foreach (var item in items)
        {
            if (item is null || !RequisitionQuantity.TryParse(item.Quantity, out var quantity) || item.Allocations is not { } nested)
                return Error(new(400, "VALIDATION_FAILED"));
            var allocations = new List<PurchaseAllocationLine>(nested.Length);
            foreach (var allocation in nested)
            {
                if (allocation is null || !RequisitionQuantity.TryParse(allocation.Quantity, out var allocated))
                    return Error(new(400, "VALIDATION_FAILED"));
                allocations.Add(new(allocation.RequisitionItemId, allocated));
            }
            lines.Add(new(item.ProductId, quantity, item.QuotationItemId, item.PriceId, allocations));
        }
        return Respond(await handler.WriteAsync(new(actor, HttpContext.TraceIdentifier, id, key, version,
            new(request.SupplierId, request.WarehouseId, request.Currency, request.ExpectedDate, request.Notes, lines)), token));
    }

    private bool TryReadActor(out Guid actor) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actor);

    private ActionResult<PurchaseOrderResponse> Respond(PurchaseOrderResult result)
    {
        if (result.Detail is not { } detail) return Error(result);
        var header = detail.Header;
        Response.Headers.ETag = $"\"{header.Version}\"";
        var response = new PurchaseOrderResponse(header.Id, header.Number, header.SupplierId, header.WarehouseId, header.Status.ToString(),
            header.Currency, header.OrderedAt, header.ExpectedDate, header.CreatedAt, header.Version, detail.Notes,
            FormatMoney(detail.TotalAmount), detail.Items.Select(item => new PurchaseOrderItemResponse(item.Id, item.ProductId,
                Quantity(item.Quantity), FormatMoney(item.UnitPrice), FormatMoney(item.LineAmount), item.QuotationItemId, item.PriceId,
                item.Allocations?.Select(a => new PurchaseAllocationResponse(a.Id, a.RequisitionItemId,
                    Quantity(a.Quantity), Quantity(a.ReceivedQuantity), Quantity(a.CancelledQuantity))).ToArray())).ToArray());
        return result.Status == 201 ? CreatedAtAction(nameof(Details), new { id = header.Id }, response) : Ok(response);
    }

    private ObjectResult Error(PurchaseOrderResult result) => result.Code is { } code
        ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
        : StatusCode(result.Status, null);

    private static PurchaseOrderSummaryResponse Map(PurchaseOrderSummary row) => new(row.Id, row.Number, row.SupplierId, row.WarehouseId,
        row.Status.ToString(), row.Currency, row.OrderedAt, row.ExpectedDate, row.CreatedAt, row.Version);
    private static string Quantity(decimal value) => value.ToString("F3", CultureInfo.InvariantCulture);
    private static string? FormatMoney(decimal? value) => value?.ToString("F4", CultureInfo.InvariantCulture);
}
