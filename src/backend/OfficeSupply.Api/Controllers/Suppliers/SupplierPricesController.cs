using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Contracts.SupplierPrices;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Api.Controllers.Suppliers;

[ApiController]
[Route("api/v1/supplier-prices")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
public sealed class SupplierPricesController(SupplierPriceHandler handler) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = SupplierPricePermissions.View)]
    [ProducesResponseType<SupplierPricePageResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<SupplierPricePageResponse>> List([FromQuery] SupplierPriceListRequest request, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        var result = await handler.ListAsync(actor, new(request.SupplierId, request.ProductId, request.Currency,
            request.AsOf, request.Page, request.PageSize), token);
        if (result.Page is not { } page) return Error(result);
        return new SupplierPricePageResponse(page.Items.Select(Map).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }

    [HttpPost]
    [Authorize(Policy = SupplierPricePermissions.Manage)]
    [ProducesResponseType<SupplierPriceResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<SupplierPriceResponse>> Create(SupplierPriceRequest request, CancellationToken token)
    {
        if (!TryReadActor(out var actor)) return Unauthorized();
        if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var key) ||
            request.EffectiveFrom is not { } date || !QuotationDraft.TryParseUnitPrice(request.UnitPrice, out var amount))
            return Error(new(400, Code: "VALIDATION_FAILED"));

        var result = await handler.CreateAsync(new(actor, HttpContext.TraceIdentifier, key, request.SupplierId,
            request.ProductId, request.Currency, amount, date, request.QuotationItemId, request.Reason), token);
        if (result.Data is not { } price) return Error(result);
        var dto = Map(price);
        Response.Headers.ETag = $"\"{dto.Version}\"";
        return CreatedAtAction(nameof(List), new
        {
            supplierId = dto.SupplierId,
            productId = dto.ProductId,
            currency = dto.Currency,
            asOf = dto.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        }, dto);
    }

    private ObjectResult Error(SupplierPriceResult result) => result.Code is { } code
        ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
        : StatusCode(result.Status, null);

    private bool TryReadActor(out Guid id) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out id);

    private static SupplierPriceResponse Map(SupplierPriceData data) =>
        new(data.Id, data.SupplierId, data.ProductId, data.QuotationItemId, data.Currency,
            data.UnitPrice?.ToString("F4", CultureInfo.InvariantCulture), data.EffectiveFrom, data.EffectiveTo,
            data.CreatedAt, data.UpdatedAt, Convert.ToBase64String(data.Version));
}
