using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OfficeSupply.Api.Security;
using OfficeSupply.Contracts.Auth;

namespace OfficeSupply.Api.Controllers.Auth;

[ApiController]
[Route("api/v1/auth")]
[Authorize(Policy = SessionAuthentication.AccountMaintenancePolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SessionController(
    SessionAuthentication authentication, IssueAntiforgeryToken antiforgery) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting(SessionAuthentication.LoginRateLimit)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        if (!await authentication.LoginAsync(HttpContext, request))
        {
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid credentials.");
        }

        antiforgery.Issue(HttpContext);
        return NoContent();
    }

    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> Me(CancellationToken cancellationToken)
    {
        var user = await authentication.GetCurrentUserAsync(User, cancellationToken);
        return user is null ? Unauthorized() : Ok(user);
    }

    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await authentication.LogoutAsync(HttpContext);
        antiforgery.Issue(HttpContext);
        return NoContent();
    }

    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        if (!await authentication.ChangePasswordAsync(HttpContext, request))
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Password change failed.");
        }

        antiforgery.Issue(HttpContext);
        return NoContent();
    }
}
