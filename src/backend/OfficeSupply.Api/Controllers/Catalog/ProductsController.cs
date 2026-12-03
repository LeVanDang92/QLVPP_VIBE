using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Categories;
using OfficeSupply.Application.Features.Products;
using OfficeSupply.Contracts.Catalog;

namespace OfficeSupply.Api.Controllers.Catalog;

[ApiController]
[Route("api/v1/products")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProductsController(ProductHandler handler) : ControllerBase
{
    [Authorize(Policy = CategoryPermissions.View)]
    [HttpGet]
    public async Task<ProductPageResponse> List([FromQuery] ProductListRequest request, CancellationToken token)
    {
        var page = await handler.ListAsync(new(request.Page, request.PageSize, request.Sort, request.Search?.Trim(),
            request.IsActive, request.CategoryId, request.UnitOfMeasureId), token);
        return new(page.Items.Select(Map).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }

    [Authorize(Policy = CategoryPermissions.View)]
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ProductResponse>> Details(Guid id, CancellationToken token) =>
        Respond(await handler.FindAsync(id, token));

    [Authorize(Policy = CategoryPermissions.Manage)]
    [ProducesResponseType<ProductResponse>(StatusCodes.Status201Created)]
    [HttpPost]
    public Task<ActionResult<ProductResponse>> Create(ProductRequest request, CancellationToken token) =>
        ExecuteAsync(null, (change, ct) => handler.CreateAsync(change, ToInput(request), ct), token);

    [Authorize(Policy = CategoryPermissions.Manage)]
    [HttpPut("{id:guid}")]
    public Task<ActionResult<ProductResponse>> Update(Guid id, ProductRequest request, CancellationToken token) =>
        ExecuteAsync(id, (change, ct) => handler.UpdateAsync(change, ToInput(request), ct), token);

    [Authorize(Policy = CategoryPermissions.Manage)]
    [HttpPost("{id:guid}/deactivate")]
    public Task<ActionResult<ProductResponse>> Deactivate(Guid id, CancellationToken token) =>
        ExecuteAsync(id, handler.DeactivateAsync, token);

    private async Task<ActionResult<ProductResponse>> ExecuteAsync(Guid? id,
        Func<ProductChange, CancellationToken, Task<ProductResult>> execute, CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
        {
            return Unauthorized();
        }

        byte[]? version = null;
        if (id is not null)
        {
            var header = Request.Headers.IfMatch.ToString();
            if (header.Length == 0)
            {
                return Problem(statusCode: 428, title: "An If-Match version is required.");
            }

            if (!MutationHeaders.TryReadVersion(header, out version))
            {
                return Problem(statusCode: 400, title: "Provide a single strong product ETag.",
                    extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });
            }
        }

        Guid? key = null;
        if (HttpMethods.IsPost(Request.Method))
        {
            if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var parsed))
            {
                return Problem(statusCode: 400, title: "An Idempotency-Key UUID is required.",
                    extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });
            }

            key = parsed;
        }

        return Respond(await execute(new(actor, HttpContext.TraceIdentifier, id, version, key), token));
    }

    private ActionResult<ProductResponse> Respond(ProductResult result)
    {
        if (result.Data is { } data)
        {
            Response.Headers.ETag = $"\"{data.Version}\"";
            var response = Map(data);
            return result.Status == 201 ? CreatedAtAction(nameof(Details), new { id = data.Id }, response) : Ok(response);
        }

        return result.Code is { } code
            ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
            : StatusCode(result.Status);
    }

    private static ProductInput ToInput(ProductRequest request) =>
        new(request.Code, request.Name, request.CategoryId, request.UnitOfMeasureId, request.Description, request.MinimumStockLevel);

    private static ProductResponse Map(ProductData data) =>
        new(data.Id, data.Code, data.Name, data.CategoryId, data.CategoryName, data.CategoryIsActive, data.UnitOfMeasureId,
            data.UnitOfMeasureName, data.UnitOfMeasureIsActive, data.Description, data.MinimumStockLevel, data.IsActive,
            data.CreatedAt, data.UpdatedAt, data.Version);
}
