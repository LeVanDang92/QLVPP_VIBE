using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Contracts.Inventory;

namespace OfficeSupply.Api.Controllers.Inventory;

[ApiController]
[Authorize(Policy = RequisitionPermissions.Consolidate)]
[Route("api/v1/consolidations/reservations")]
public sealed class StockReservationsController(StockReservationHandler handler) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<StockReservationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<StockReservationResponse>> Create(StockReservationRequest request, CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Unauthorized();
        if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var key))
            return InvalidHeader("An Idempotency-Key UUID is required.");

        var result = await handler.CreateAsync(actor, HttpContext.TraceIdentifier, key, request.RequisitionItemId,
            request.WarehouseId, request.Quantity, token);
        if (result.Data is { } reservation)
        {
            Response.Headers.ETag = $"\"{reservation.Version}\"";
            return StatusCode(result.Status, new StockReservationResponse(reservation.Id, reservation.RequisitionItemId,
                reservation.WarehouseId, Quantity(reservation.Quantity), Quantity(reservation.ActiveHeld), reservation.Version));
        }

        return Failure(result);
    }

    [HttpPost("{id:guid}/release")]
    [ProducesResponseType<StockReservationReleaseResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<StockReservationReleaseResponse>> Release(Guid id, StockReservationReleaseRequest request, CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Unauthorized();
        if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var key))
            return InvalidHeader("An Idempotency-Key UUID is required.");

        var ifMatch = Request.Headers.IfMatch.ToString();
        if (ifMatch.Length == 0)
            return Problem(statusCode: 428, title: "An If-Match version is required.");
        if (!MutationHeaders.TryReadVersion(ifMatch, out var version))
            return InvalidHeader("Provide a single strong reservation ETag.");

        var result = await handler.ReleaseAsync(actor, HttpContext.TraceIdentifier, key, id, version, request.Reason, token);
        if (result.Data is { } reservation)
        {
            Response.Headers.ETag = $"\"{reservation.Version}\"";
            return Ok(new StockReservationReleaseResponse(reservation.Id, reservation.RequisitionItemId,
                reservation.WarehouseId, Quantity(reservation.Quantity), Quantity(reservation.ConsumedQuantity),
                Quantity(reservation.ReleasedQuantity), Quantity(reservation.ActiveHeld), reservation.Version));
        }

        return Failure(result);
    }

    private ObjectResult InvalidHeader(string title) => Problem(statusCode: 400, title: title,
        extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });

    private ActionResult Failure(StockReservationResult result) =>
        result.Code is { } code
            ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
            : StatusCode(result.Status);

    private static string Quantity(decimal value) => value.ToString("F3", CultureInfo.InvariantCulture);
}
