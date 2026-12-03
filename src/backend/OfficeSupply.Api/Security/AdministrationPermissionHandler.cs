using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Api.Security;

internal sealed class AdministrationPermissionHandler(IPermissionReader permissions)
    : AuthorizationHandler<AdministrationPermissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context, AdministrationPermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return;
        }

        var token = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        var scopes = await permissions.GetScopesAsync(userId, requirement.Permission, token);
        var allowed = requirement.ExactScope is { } exact ? scopes.Contains(exact) :
            scopes.Contains(PermissionScope.All) || !requirement.GlobalOnly && scopes.Contains(PermissionScope.Department);
        if (allowed)
        {
            context.Succeed(requirement);
        }
    }
}
