using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Contracts.Inventory;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Api.Controllers.Inventory;

[ApiController]
[Authorize]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class InventoryQueriesController(InventoryQueryHandler handler) : ControllerBase
{
    [HttpGet("stock-balances")]
    public async Task<ActionResult<InventoryPageResponse<StockBalanceResponse>>> Balances(
        [FromQuery] StockBalanceListRequest request, CancellationToken token)
    {
        if (!TryGetActor(out var actor)) return Unauthorized();
        var page = await handler.BalancesAsync(actor, new(request.Page, request.PageSize, request.Sort, request.WarehouseId,
            request.DepartmentId, request.ProductId, Clean(request.Search)), token);
        return MapPage(page, row => new StockBalanceResponse(MapItem(row.Item),
            Quantity(row.OnHand), Quantity(row.Reserved), Quantity(row.Available)));
    }

    [HttpGet("stock-movements")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<InventoryPageResponse<StockMovementResponse>>> Movements(
        [FromQuery] StockMovementListRequest request, CancellationToken token)
    {
        if (!TryGetActor(out var actor)) return Unauthorized();
        if (!InventoryDateRange.TryResolve(request.From, request.To, out var from, out var to))
        {
            return Problem(statusCode: 400, title: "Provide a valid Vietnam business date range.",
                extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });
        }

        var movementType = request.MovementType is { } type ? Enum.Parse<StockMovementType>(type) : (StockMovementType?)null;
        var page = await handler.MovementsAsync(actor, new(request.Page, request.PageSize, request.Sort,
            request.WarehouseId, request.ProductId, movementType, from, to), token);
        return MapPage(page, row => new StockMovementResponse(row.Id, MapItem(row.Item), row.MovementType.ToString(),
            Quantity(row.QuantityDelta), row.OccurredAt, row.SourceType.ToString(), row.ReversesMovementId));
    }

    [HttpGet("stock-balances/options")]
    public async Task<ActionResult<InventoryPageResponse<InventoryOptionResponse>>> Options(
        [FromQuery] InventoryOptionsRequest request, CancellationToken token)
    {
        if (!TryGetActor(out var actor)) return Unauthorized();
        if (request.Kind is not { } kind) return BadRequest();
        var page = await handler.OptionsAsync(actor, new(request.Page, request.PageSize, kind, request.View,
            request.WarehouseId, Clean(request.Search)), token);
        return MapPage(page, row => new InventoryOptionResponse(row.Id, row.Code, row.Name));
    }

    private ActionResult<InventoryPageResponse<TResponse>> MapPage<TRow, TResponse>(
        AdministrationPage<TRow>? page, Func<TRow, TResponse> map) =>
        page is null ? StatusCode(403) : new InventoryPageResponse<TResponse>(
            page.Items.Select(map).ToArray(), page.Page, page.PageSize, page.TotalCount);

    private bool TryGetActor(out Guid actor) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actor);

    private static string? Clean(string? search) => string.IsNullOrWhiteSpace(search) ? null : search.Trim();

    private static string Quantity(decimal value) => value.ToString("F3", CultureInfo.InvariantCulture);

    private static InventoryItemResponse MapItem(InventoryItem row) => new(
        row.WarehouseId, row.WarehouseCode, row.WarehouseName, row.DepartmentId, row.WarehouseActive,
        row.ProductId, row.ProductCode, row.ProductName, row.ProductActive, row.UnitOfMeasureId, row.UnitCode, row.UnitName);
}
