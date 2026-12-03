using Microsoft.AspNetCore.Antiforgery;

namespace OfficeSupply.Api.Security;

public sealed class IssueAntiforgeryToken(IAntiforgery antiforgery)
{
    internal void Issue(HttpContext context)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        var requestToken = tokens.RequestToken
            ?? throw new InvalidOperationException("The antiforgery service did not issue a request token.");
        context.Response.Cookies.Append("XSRF-TOKEN", requestToken, new CookieOptions
        {
            Path = "/",
            Secure = true,
            HttpOnly = false,
            SameSite = SameSiteMode.Lax
        });
    }
}
