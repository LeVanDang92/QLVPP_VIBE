using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Warehouses;
using OfficeSupply.Contracts.Inventory;

namespace OfficeSupply.Api.Controllers.Inventory;

[ApiController]
[Authorize]
[Route("api/v1/warehouses")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WarehousesController(WarehouseHandler handler) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<WarehousePageResponse>> List([FromQuery] WarehouseListRequest request, CancellationToken token)
    {
        if (!TryGetActor(out var actor))
        {
            return Unauthorized();
        }

        var page = await handler.ListAsync(actor, new(request.Page, request.PageSize, request.Sort, request.Search?.Trim(),
            request.IsActive, request.DepartmentId, request.WarehouseKind), token);
        return page is null ? StatusCode(403) : new WarehousePageResponse(page.Items.Select(Map).ToArray(), page.Page,
            page.PageSize, page.TotalCount);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<WarehouseResponse>> Details(Guid id, CancellationToken token) =>
        TryGetActor(out var actor) ? Respond(await handler.FindAsync(actor, id, token)) : Unauthorized();

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [ProducesResponseType<WarehouseResponse>(StatusCodes.Status201Created)]
    [HttpPost]
    public Task<ActionResult<WarehouseResponse>> Create(WarehouseCreateRequest request, CancellationToken token) =>
        ExecuteAsync(new(default, HttpContext.TraceIdentifier, Code: request.Code, Name: request.Name,
            DepartmentId: request.DepartmentId), handler.CreateAsync, token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpPut("{id:guid}")]
    public Task<ActionResult<WarehouseResponse>> Update(Guid id, WarehouseUpdateRequest request, CancellationToken token) =>
        ExecuteAsync(new(default, HttpContext.TraceIdentifier, id, request.Code, request.Name), handler.UpdateAsync, token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpPost("{id:guid}/deactivate")]
    public Task<ActionResult<WarehouseResponse>> Deactivate(Guid id, CancellationToken token) =>
        ExecuteAsync(new(default, HttpContext.TraceIdentifier, id), handler.DeactivateAsync, token);

    private async Task<ActionResult<WarehouseResponse>> ExecuteAsync(WarehouseChange change,
        Func<WarehouseChange, CancellationToken, Task<WarehouseResult>> execute, CancellationToken token)
    {
        if (!TryGetActor(out var actor))
        {
            return Unauthorized();
        }

        byte[]? version = null;
        if (change.Id is not null)
        {
            var header = Request.Headers.IfMatch.ToString();
            if (header.Length == 0)
            {
                return Problem(statusCode: 428, title: "An If-Match version is required.");
            }

            if (!MutationHeaders.TryReadVersion(header, out version))
            {
                return InvalidHeader("Provide a single strong warehouse ETag.");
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

        return Respond(await execute(change with { Actor = actor, Version = version, Key = key }, token));
    }

    private bool TryGetActor(out Guid actor) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actor);

    private ObjectResult InvalidHeader(string title) => Problem(statusCode: 400, title: title,
        extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });

    private ActionResult<WarehouseResponse> Respond(WarehouseResult result)
    {
        if (result.Data is { } warehouse)
        {
            Response.Headers.ETag = $"\"{warehouse.Version}\"";
            var response = Map(warehouse);
            return result.Status == 201 ? CreatedAtAction(nameof(Details), new { id = warehouse.Id }, response) : Ok(response);
        }

        return result.Code is { } code
            ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
            : StatusCode(result.Status);
    }

    private static WarehouseResponse Map(WarehouseData data) =>
        new(data.Id, data.Code, data.Name, data.DepartmentId, data.DepartmentName,
            data.IsActive, data.CreatedAt, data.UpdatedAt, data.Version);
}
