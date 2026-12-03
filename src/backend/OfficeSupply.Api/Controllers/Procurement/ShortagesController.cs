using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Contracts.Procurement;

namespace OfficeSupply.Api.Controllers.Procurement;

[ApiController]
[Authorize(Policy = RequisitionPermissions.Consolidate)]
[Route("api/v1/consolidations/shortages")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ShortagesController(ShortageHandler handler) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ShortagePageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ShortagePageResponse>> List([FromQuery] ShortageListRequest request, CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Unauthorized();
        var result = await handler.ListAsync(actor, new(request.CycleId, request.DepartmentId, request.ProductId,
            request.RequisitionId, request.ShortageStatus, request.Sort, request.Page, request.PageSize), token);
        if (result.Page is { } page)
            return new ShortagePageResponse(page.Items.Select(MapLine).ToArray(), page.Page, page.PageSize, page.TotalCount);

        return result.Code is { } code
            ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
            : StatusCode(result.Status);
    }

    private static ShortageLineResponse MapLine(ShortageLine line) => new(line.RequisitionItemId, line.RequisitionId,
        line.RequisitionNumber, line.CycleId, line.CycleCode, MapReference(line.Department), MapReference(line.Product),
        MapReference(line.UnitOfMeasure), Quantity(line.Requested), Quantity(line.Coverage.Fulfilled), Quantity(line.Coverage.Reserved),
        Quantity(line.Coverage.OpenPurchase), Quantity(line.Shortage), line.ReservationEligibilityIssues);

    private static ShortageReferenceResponse MapReference(ShortageReference item) => new(item.Id, item.Code, item.Name);

    private static string Quantity(decimal value) => value.ToString("F3", CultureInfo.InvariantCulture);

    [HttpGet("options")]
    [ProducesResponseType<ConsolidationPageResponse<ShortageReferenceResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ConsolidationPageResponse<ShortageReferenceResponse>>> Options(
        [FromQuery] ShortageOptionsRequest request, CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Unauthorized();
        if (request.Kind is not { } kind)
            return BadRequest();
        var page = await handler.OptionsAsync(actor, kind, request.Search, request.Page, request.PageSize, token);
        return page is null ? StatusCode(403) :
            new ConsolidationPageResponse<ShortageReferenceResponse>(page.Items.Select(MapReference).ToArray(),
                page.Page, page.PageSize, page.TotalCount);
    }

    [HttpGet("~/api/v1/consolidations/requisition-items/{id:guid}/reservations")]
    [ProducesResponseType<ConsolidationPageResponse<ReservationHistoryLineResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ConsolidationPageResponse<ReservationHistoryLineResponse>>> Reservations(
        Guid id, [FromQuery] ConsolidationPageRequest request, CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Unauthorized();
        var result = await handler.ReservationsAsync(actor, id, request.Page, request.PageSize, token);
        if (result.Page is { } page)
            return new ConsolidationPageResponse<ReservationHistoryLineResponse>(
                page.Items.Select(row => new ReservationHistoryLineResponse(row.Id, row.RequisitionItemId, MapReference(row.Warehouse),
                    Quantity(row.Quantity), Quantity(row.ConsumedQuantity), Quantity(row.ReleasedQuantity), Quantity(row.ActiveHeld),
                    row.CreatedAt, Convert.ToBase64String(row.Version))).ToArray(), page.Page, page.PageSize, page.TotalCount);

        return result.Code is { } code
            ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
            : StatusCode(result.Status);
    }
}
