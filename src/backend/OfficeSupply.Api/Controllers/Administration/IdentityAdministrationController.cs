using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Contracts.Administration;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Api.Controllers.Administration;

[ApiController]
[Authorize(Policy = AdministrationPermissions.Identity)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1")]
public sealed class IdentityAdministrationController(IAdministrationQueries queries, IAdministrationWriter writer)
    : AdministrationCommandsController(writer)
{
    [HttpGet("users/{id:guid}")]
    public Task<ActionResult<AdministrationDetailResponse>> UserDetails(Guid id, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "user.detail", Id: id), "users", token);

    [ProducesResponseType<AdministrationDetailResponse>(StatusCodes.Status201Created)]
    [HttpPost("users")]
    public Task<ActionResult<AdministrationDetailResponse>> CreateUser(CreateUserRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "user.create", Name: request.Name.Trim(), Email: request.Email.Trim(),
            InitialPassword: request.InitialPassword, EmployeeId: request.EmployeeId), "users", token);

    [HttpPut("users/{id:guid}")]
    public Task<ActionResult<AdministrationDetailResponse>> UpdateUser(Guid id, UpdateUserRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "user.update", Id: id, Name: request.Name.Trim(), Email: request.Email.Trim(),
            EmployeeId: request.EmployeeId), "users", token);

    [HttpPost("users/{id:guid}/deactivate")]
    public Task<ActionResult<AdministrationDetailResponse>> DeactivateUser(Guid id, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "user.deactivate", Id: id), "users", token);

    [HttpPost("users/{id:guid}/roles")]
    public Task<ActionResult<AdministrationDetailResponse>> ReplaceUserRoles(Guid id, ReplaceUserRolesRequest request,
        CancellationToken token) => ExecuteAsync(new(Guid.Empty, "", "user.roles", Id: id, RoleIds: request.RoleIds), "users", token);

    [HttpPost("users/{id:guid}/warehouses")]
    public Task<ActionResult<AdministrationDetailResponse>> ReplaceUserWarehouseAssignments(Guid id,
        ReplaceUserWarehouseAssignmentsRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "user.warehouses", Id: id, WarehouseIds: request.WarehouseIds), "users", token);

    [HttpGet("users/{id:guid}/warehouse-options")]
    public async Task<ActionResult<WarehouseAssignmentPageResponse>> WarehouseOptions(Guid id,
        [FromQuery] AdministrationListRequest request, CancellationToken token)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
        {
            return Unauthorized();
        }

        var (status, page) = await queries.GetWarehouseOptionsAsync(actor, id, request.ToQuery(), token);
        return page is null ? StatusCode(status) : new WarehouseAssignmentPageResponse(
            page.Items.Select(warehouse => warehouse.ToResponse()).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }

    [HttpGet("roles/{id:guid}")]
    public Task<ActionResult<AdministrationDetailResponse>> RoleDetails(Guid id, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "role.detail", Id: id), "roles", token);

    [ProducesResponseType<AdministrationDetailResponse>(StatusCodes.Status201Created)]
    [HttpPost("roles")]
    public Task<ActionResult<AdministrationDetailResponse>> CreateRole(RoleRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "role.create", Name: request.Name.Trim()), "roles", token);

    [HttpPut("roles/{id:guid}")]
    public Task<ActionResult<AdministrationDetailResponse>> UpdateRole(Guid id, RoleRequest request, CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "role.update", Id: id, Name: request.Name.Trim()), "roles", token);

    [HttpPut("roles/{id:guid}/permissions")]
    public Task<ActionResult<AdministrationDetailResponse>> ReplacePermissions(Guid id, ReplaceRolePermissionsRequest request,
        CancellationToken token) =>
        ExecuteAsync(new(Guid.Empty, "", "role.permissions", Id: id, Grants: request.Grants.Select(
            grant => grant is not null && Enum.TryParse<PermissionScope>(grant.Scope, out var scope) && scope.ToString() == grant.Scope
                ? new AdministrationGrant(grant.Permission, scope)
                : new AdministrationGrant("", (PermissionScope)(-1))).ToArray()), "roles", token);

    [HttpGet("users")]
    public async Task<AdministrationPageResponse> Users([FromQuery] AdministrationListRequest request, CancellationToken token) =>
        (await queries.GetUsersAsync(request.ToQuery(), token)).ToResponse();

    [HttpGet("roles")]
    public async Task<AdministrationPageResponse> Roles([FromQuery] AdministrationListRequest request, CancellationToken token) =>
        (await queries.GetRolesAsync(request.ToQuery(), token)).ToResponse();

    [HttpGet("permissions")]
    public async Task<AdministrationPageResponse> Permissions([FromQuery] AdministrationListRequest request, CancellationToken token) =>
        (await queries.GetPermissionsAsync(request.ToQuery(), token)).ToResponse();
}
