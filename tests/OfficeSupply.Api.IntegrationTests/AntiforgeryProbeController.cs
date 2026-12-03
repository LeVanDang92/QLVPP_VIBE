using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OfficeSupply.Api.IntegrationTests;

[ApiController]
[AllowAnonymous]
public sealed class AntiforgeryProbeController : ControllerBase
{
    [Route("api/v1/test/antiforgery")]
    [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
    public IActionResult Mutate()
    {
        return NoContent();
    }
}
