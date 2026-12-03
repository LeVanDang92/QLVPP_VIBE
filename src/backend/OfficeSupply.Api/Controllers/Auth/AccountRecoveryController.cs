using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OfficeSupply.Api.Security;
using OfficeSupply.Contracts.Auth;

namespace OfficeSupply.Api.Controllers.Auth;

[ApiController]
[AllowAnonymous]
[EnableRateLimiting(AccountRecovery.RateLimitPolicy)]
[Route("api/v1/auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountRecoveryController(AccountRecoveryQueue queue, AccountRecovery recovery, AccountAudit audit) : ControllerBase
{
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [HttpPost("forgot-password")]
    public IActionResult ForgotPassword(ForgotPasswordRequest request)
    {
        if (!recovery.DeliveryEnabled)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Account recovery delivery is unavailable.");
        }

        queue.Enqueue(request.Email.Trim());
        return NoContent();
    }

    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [HttpPost("confirm-email")]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailRequest request, CancellationToken token)
    {
        if (!await recovery.ConfirmAsync(request))
        {
            return InvalidLink();
        }

        await audit.RecordAsync("auth.email.confirm", request.UserId, HttpContext.TraceIdentifier, token);
        return NoContent();
    }

    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken token)
    {
        if (!await recovery.ResetAsync(request))
        {
            return InvalidLink();
        }

        await audit.RecordAsync("auth.password.reset", request.UserId, HttpContext.TraceIdentifier, token);
        return NoContent();
    }

    private ObjectResult InvalidLink() =>
        Problem(statusCode: StatusCodes.Status400BadRequest, title: "Account recovery could not be completed.");
}
