using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Suppliers;
using OfficeSupply.Contracts.Suppliers;

namespace OfficeSupply.Api.Controllers.Suppliers;

[ApiController]
[Route("api/v1/suppliers")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SuppliersController(SupplierHandler handler) : ControllerBase
{
    [Authorize(Policy = SupplierPermissions.View)]
    [HttpGet]
    public async Task<SupplierPageResponse> List([FromQuery] SupplierListRequest request, CancellationToken token)
    {
        var page = await handler.ListAsync(new(request.Page, request.PageSize, request.Sort, request.Search?.Trim(), request.IsActive), token);
        return new(page.Items.Select(Map).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }

    [Authorize(Policy = SupplierPermissions.View)]
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SupplierResponse>> Details(Guid id, CancellationToken token) =>
        Respond(await handler.FindAsync(id, token));

    [Authorize(Policy = SupplierPermissions.Manage)]
    [ProducesResponseType<SupplierResponse>(StatusCodes.Status201Created)]
    [HttpPost]
    public Task<ActionResult<SupplierResponse>> Create(SupplierRequest request, CancellationToken token) =>
        ExecuteAsync(null, request, handler.CreateAsync, token);

    [Authorize(Policy = SupplierPermissions.Manage)]
    [HttpPut("{id:guid}")]
    public Task<ActionResult<SupplierResponse>> Update(Guid id, SupplierRequest request, CancellationToken token) =>
        ExecuteAsync(id, request, handler.UpdateAsync, token);

    [Authorize(Policy = SupplierPermissions.Manage)]
    [HttpPost("{id:guid}/deactivate")]
    public Task<ActionResult<SupplierResponse>> Deactivate(Guid id, CancellationToken token) =>
        ExecuteAsync(id, null, handler.DeactivateAsync, token);

    private async Task<ActionResult<SupplierResponse>> ExecuteAsync(Guid? id, SupplierRequest? request,
        Func<SupplierChange, CancellationToken, Task<SupplierResult>> execute, CancellationToken token)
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
                return Problem(statusCode: 400, title: "Provide a single strong supplier ETag.",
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

        return Respond(await execute(new(actor, HttpContext.TraceIdentifier, id,
            request is null ? null : new(request.Code, request.Name, request.Email, request.Phone, request.Address),
            version, key), token));
    }

    private ActionResult<SupplierResponse> Respond(SupplierResult result)
    {
        if (result.Data is { } supplier)
        {
            Response.Headers.ETag = $"\"{supplier.Version}\"";
            var response = Map(supplier);
            return result.Status == 201 ? CreatedAtAction(nameof(Details), new { id = supplier.Id }, response) : Ok(response);
        }

        return result.Code is { } code
            ? Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code })
            : StatusCode(result.Status);
    }

    private static SupplierResponse Map(SupplierData data) =>
        new(data.Id, data.Code, data.Name, data.Email, data.Phone, data.Address,
            data.IsActive, data.CreatedAt, data.UpdatedAt, data.Version);
}
