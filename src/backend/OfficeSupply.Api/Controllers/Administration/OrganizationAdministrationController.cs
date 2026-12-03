using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Contracts.Administration;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Api.Controllers.Administration;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1")]
public sealed class OrganizationAdministrationController(
    IAdministrationQueries queries, IPermissionReader permissions, IDepartmentManagerWriter managers,
    IAdministrationWriter writer, IAuthorizationService authorization) : AdministrationCommandsController(writer)
{
    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpGet("departments/{id:guid}")]
    public Task<ActionResult<AdministrationDetailResponse>> DepartmentDetails(Guid id, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "department.detail", Id: id), "departments", token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [ProducesResponseType<AdministrationDetailResponse>(StatusCodes.Status201Created)]
    [HttpPost("departments")]
    public Task<ActionResult<AdministrationDetailResponse>> CreateDepartment(DepartmentRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "department.create", Name: request.Name.Trim(), Code: request.Code.Trim()), "departments", token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpPut("departments/{id:guid}")]
    public Task<ActionResult<AdministrationDetailResponse>> UpdateDepartment(Guid id, DepartmentRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "department.update", Id: id, Name: request.Name.Trim(), Code: request.Code.Trim()),
            "departments", token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpPost("departments/{id:guid}/deactivate")]
    public Task<ActionResult<AdministrationDetailResponse>> DeactivateDepartment(Guid id, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "department.deactivate", Id: id), "departments", token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpGet("employees/{id:guid}")]
    public Task<ActionResult<AdministrationDetailResponse>> EmployeeDetails(Guid id, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "employee.detail", Id: id), "employees", token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [ProducesResponseType<AdministrationDetailResponse>(StatusCodes.Status201Created)]
    [HttpPost("employees")]
    public Task<ActionResult<AdministrationDetailResponse>> CreateEmployee(EmployeeRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "employee.create", Name: request.Name.Trim(), Code: request.Code.Trim(),
            Email: request.Email.Trim(), DepartmentId: request.DepartmentId), "employees", token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpPut("employees/{id:guid}")]
    public Task<ActionResult<AdministrationDetailResponse>> UpdateEmployee(Guid id, EmployeeRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "employee.update", Id: id, Name: request.Name.Trim(), Code: request.Code.Trim(),
            Email: request.Email.Trim(), DepartmentId: request.DepartmentId), "employees", token);

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpPost("employees/{id:guid}/deactivate")]
    public Task<ActionResult<AdministrationDetailResponse>> DeactivateEmployee(Guid id, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "employee.deactivate", Id: id), "employees", token);

    [Authorize]
    [HttpGet("departments")]
    public async Task<ActionResult<AdministrationPageResponse>> Departments([FromQuery] AdministrationListRequest request,
        [FromQuery] bool options, CancellationToken token)
    {
        if (!options)
        {
            var authorized = await authorization.AuthorizeAsync(User, AdministrationPermissions.Organization);
            if (!authorized.Succeeded)
            {
                return Forbid();
            }

            return (await queries.GetDepartmentsAsync(request.ToQuery(), await GetAccessAsync(token), token)).ToResponse();
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
        {
            return Unauthorized();
        }

        var activeDepartment = await permissions.GetActiveDepartmentAsync(actor, token);
        return (await queries.GetDepartmentsAsync(request.ToQuery(), new OrganizationAccess(false, activeDepartment), token)).ToResponse();
    }

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpGet("employees")]
    public async Task<AdministrationPageResponse> Employees([FromQuery] AdministrationListRequest request, CancellationToken token)
    {
        var access = await GetAccessAsync(token);
        return (await queries.GetEmployeesAsync(request.ToQuery(), access, token)).ToResponse();
    }

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpGet("departments/{id:guid}/managers")]
    public async Task<ActionResult<DepartmentManagersResponse>> Managers(Guid id, [FromQuery] AdministrationListRequest request,
        CancellationToken token)
    {
        var access = await GetAccessAsync(token);
        var result = await queries.GetDepartmentManagersAsync(id, access, token);
        if (result is null)
        {
            return NotFound();
        }

        var candidates = await queries.GetManagerCandidatesAsync(id, access, request.ToQuery(), token);
        return WithVersion(result, candidates.ToResponse());
    }

    [Authorize(Policy = AdministrationPermissions.Organization)]
    [HttpPut("departments/{id:guid}/managers")]
    public async Task<ActionResult<DepartmentManagersResponse>> ReplaceManagers(
        Guid id, ReplaceDepartmentManagersRequest request, CancellationToken token)
    {
        var header = Request.Headers.IfMatch.ToString();
        if (header.Length == 0)
        {
            return Problem(statusCode: 428, title: "An If-Match version is required.");
        }

        if (!MutationHeaders.TryReadVersion(header, out var version))
        {
            return Problem(statusCode: 400, title: "Provide a single strong department ETag.");
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
        {
            return Unauthorized();
        }

        var result = await managers.ReplaceAsync(
            new ReplaceDepartmentManagersCommand(id, actor, request.ManagerUserIds, version, HttpContext.TraceIdentifier), token);
        return result.Status switch
        {
            ReplaceDepartmentManagersStatus.Updated when result.Data is not null => WithVersion(result.Data),
            ReplaceDepartmentManagersStatus.Forbidden => Forbid(),
            ReplaceDepartmentManagersStatus.NotFound => NotFound(),
            ReplaceDepartmentManagersStatus.Stale => Problem(statusCode: 412, title: "The department version has changed.",
                extensions: new Dictionary<string, object?> { ["code"] = "CONCURRENCY_CONFLICT" }),
            ReplaceDepartmentManagersStatus.InvalidManagers =>
                Problem(statusCode: 400, title: "One or more accounts are not eligible managers for this department.",
                    extensions: new Dictionary<string, object?> { ["code"] = "VALIDATION_FAILED" }),
            _ => throw new InvalidOperationException("Unexpected manager assignment result.")
        };
    }

    private DepartmentManagersResponse WithVersion(DepartmentManagers result, AdministrationPageResponse? candidates = null)
    {
        var version = Convert.ToBase64String(result.Version);
        Response.Headers.ETag = $"\"{version}\"";
        return new DepartmentManagersResponse(result.DepartmentId, result.ManagerUserIds, version, candidates);
    }

    private async Task<OrganizationAccess> GetAccessAsync(CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return new OrganizationAccess(false, null);
        }

        var scopes = await permissions.GetScopesAsync(userId, AdministrationPermissions.Organization, token);
        return scopes.Contains(PermissionScope.All)
            ? new OrganizationAccess(true, null)
            : new OrganizationAccess(false, scopes.Contains(PermissionScope.Department)
                ? await permissions.GetActiveDepartmentAsync(userId, token)
                : null);
    }
}
