using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Api.Security;

namespace OfficeSupply.Api.Controllers.Auth;

[ApiController]
[Route("api/v1/auth/csrf")]
public sealed class AntiforgeryController(IssueAntiforgeryToken antiforgery) : ControllerBase
{
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public IActionResult Issue()
    {
        antiforgery.Issue(HttpContext);
        return NoContent();
    }
}
