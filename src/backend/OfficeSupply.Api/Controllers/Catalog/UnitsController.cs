using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Categories;
using OfficeSupply.Application.Features.Units;
using OfficeSupply.Contracts.Catalog;

namespace OfficeSupply.Api.Controllers.Catalog;

[ApiController]
[Route("api/v1/units")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class UnitsController(UnitOfMeasureHandler handler) : ControllerBase
{
    [Authorize(Policy = CategoryPermissions.View)]
    [HttpGet]
    public async Task<UnitOfMeasurePageResponse> List([FromQuery] UnitOfMeasureListRequest request, CancellationToken token)
    {
        var page = await handler.ListAsync(new(request.Page, request.PageSize, request.Sort, request.Search?.Trim(), request.IsActive), token);
        return new(page.Items.Select(Map).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }

    [Authorize(Policy = CategoryPermissions.View)]
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UnitOfMeasureResponse>> Details(Guid id, CancellationToken token) =>
        Respond(await handler.FindAsync(id, token));

    [Authorize(Policy = CategoryPermissions.Manage)]
    [ProducesResponseType<UnitOfMeasureResponse>(StatusCodes.Status201Created)]
    [HttpPost]
    public Task<ActionResult<UnitOfMeasureResponse>> Create(UnitOfMeasureRequest request, CancellationToken token) =>
        ExecuteAsync(null, request, handler.CreateAsync, token);

    [Authorize(Policy = CategoryPermissions.Manage)]
    [HttpPut("{id:guid}")]
    public Task<ActionResult<UnitOfMeasureResponse>> Update(Guid id, UnitOfMeasureRequest request, CancellationToken token) =>
        ExecuteAsync(id, request, handler.UpdateAsync, token);

    [Authorize(Policy = CategoryPermissions.Manage)]
    [HttpPost("{id:guid}/deactivate")]
    public Task<ActionResult<UnitOfMeasureResponse>> Deactivate(Guid id, CancellationToken token) =>
        ExecuteAsync(id, null, handler.DeactivateAsync, token);

    private async Task<ActionResult<UnitOfMeasureResponse>> ExecuteAsync(Guid? id, UnitOfMeasureRequest? request,
        Func<UnitOfMeasureChange, CancellationToken, Task<UnitOfMeasureResult>> execute, CancellationToken token)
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
                return Problem(statusCode: 400, title: "Provide a single strong unit ETag.",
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

        return Respond(await execute(new(actor, HttpContext.TraceIdentifier, id, request?.Code, request?.Name, version, key), token));
    }

    private ActionResult<UnitOfMeasureResponse> Respond(UnitOfMeasureResult result)
    {
        if (result.Data is { } unit)
        {
            Response.Headers.ETag = $"\"{unit.Version}\"";
            var response = Map(unit);
            return result.Status == 201 ? CreatedAtAction(nameof(Details), new { id = unit.Id }, response) : Ok(response);
        }

        return result.Code is { } code
            ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
            : StatusCode(result.Status);
    }

    private static UnitOfMeasureResponse Map(UnitOfMeasureData data) =>
        new(data.Id, data.Code, data.Name, data.IsActive, data.CreatedAt, data.UpdatedAt, data.Version);
}
