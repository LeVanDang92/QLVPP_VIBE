using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Contracts.Administration;

namespace OfficeSupply.Api.Controllers.Administration;

public abstract class AdministrationCommandsController(IAdministrationWriter writer) : ControllerBase
{
    protected async Task<ActionResult<AdministrationDetailResponse>> ExecuteAsync(AdministrationChange change, string directory,
        CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
        {
            return Unauthorized();
        }

        change = change with { ActorId = actor, CorrelationId = HttpContext.TraceIdentifier };
        if (change.Id is not null && !HttpMethods.IsGet(Request.Method))
        {
            var header = Request.Headers.IfMatch.ToString();
            if (header.Length == 0)
            {
                return Problem(statusCode: 428, title: "An If-Match version is required.");
            }

            if (!MutationHeaders.TryReadVersion(header, out var version))
            {
                return Problem(statusCode: 400, title: "Provide a single strong ETag.");
            }

            change = change with { Version = version };
        }

        if (HttpMethods.IsPost(Request.Method))
        {
            if (!MutationHeaders.TryReadKey(Request.Headers["Idempotency-Key"].ToString(), out var key))
            {
                return Problem(statusCode: 400, title: "An Idempotency-Key UUID is required.",
                    extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" });
            }

            change = change with { IdempotencyKey = key };
        }

        var result = await writer.ExecuteAsync(change, token);
        if (result.Data is { } data)
        {
            Response.Headers.ETag = $"\"{data.Version}\"";
            var response = new AdministrationDetailResponse(data.Id, data.Name, data.Version, data.Code, data.Email,
                data.IsActive, data.DepartmentId, data.EmployeeId, data.RoleIds, data.Grants?.Select(
                    grant => new PermissionGrantRequest(grant.Permission, grant.Scope.ToString())).ToArray(),
                data.WarehouseAssignments?.Select(warehouse => warehouse.ToResponse()).ToArray());
            if (result.Status == 201)
            {
                return Created($"/api/v1/{directory}/{data.Id:D}", response);
            }

            return Ok(response);
        }

        if (result.Code is { } code)
        {
            return Problem(statusCode: result.Status, extensions: new Dictionary<string, object?> { ["code"] = code });
        }

        return StatusCode(result.Status);
    }
}
