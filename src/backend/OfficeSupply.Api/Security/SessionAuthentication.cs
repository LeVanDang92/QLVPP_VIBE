using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.Security;

public sealed class SessionAuthentication(
    OfficeSupplyDbContext database,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    IPasswordHasher<ApplicationUser> passwordHasher,
    UserSessionStore sessions,
    AccountAudit audit)
{
    internal const string SessionClaim = "qlvpp:session";
    internal const string PasswordChangedClaim = "qlvpp:password-changed";
    internal const string AccountMaintenancePolicy = "AccountMaintenance";
    internal const string LoginRateLimit = "IdentityLogin";
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), Guid.NewGuid().ToString("N")));

    internal async Task<bool> LoginAsync(HttpContext context, LoginRequest request)
    {
        var user = await users.FindByNameAsync(request.UserName.Trim());
        if (user is null || !user.IsActive)
        {
            _ = passwordHasher.VerifyHashedPassword(user ?? new ApplicationUser(), DummyPasswordHash.Value, request.Password);
            await audit.RecordAsync("auth.login.failed", null, context.TraceIdentifier, context.RequestAborted);
            return false;
        }

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            await audit.RecordAsync("auth.login.failed", null, context.TraceIdentifier, context.RequestAborted);
            return false;
        }

        var principal = await signIn.CreateUserPrincipalAsync(user);
        var sessionId = await sessions.CreateAsync(user, context.RequestAborted);
        if (principal.Identity is not ClaimsIdentity identity)
        {
            throw new InvalidOperationException("Expected an Identity principal.");
        }

        identity.AddClaim(new Claim(SessionClaim, sessionId.ToString()));
        if (!user.MustChangePassword)
        {
            identity.AddClaim(new Claim(PasswordChangedClaim, "true"));
        }

        await audit.RecordAsync("auth.login.succeeded", user.Id, context.TraceIdentifier, context.RequestAborted);
        await context.SignInAsync(IdentityConstants.ApplicationScheme, principal, new AuthenticationProperties
        {
            IsPersistent = false,
            AllowRefresh = false
        });
        context.User = principal;
        return true;
    }

    internal async Task<CurrentUserResponse?> GetCurrentUserAsync(ClaimsPrincipal principal, CancellationToken token)
    {
        var user = await users.GetUserAsync(principal);
        if (user is null)
        {
            return null;
        }

        var employee = await database.Employees.AsNoTracking()
            .Where(item => item.Id == user.EmployeeId && item.IsActive &&
                database.Departments.Any(department => department.Id == item.DepartmentId && department.IsActive))
            .Select(item => new { item.Name, item.DepartmentId }).SingleOrDefaultAsync(token);
        var roles = await users.GetRolesAsync(user);
        var grants = await (
            from linkedRole in database.UserRoles
            join grant in database.RolePermissions on linkedRole.RoleId equals grant.RoleId
            join permission in database.Permissions on grant.PermissionId equals permission.Id
            where linkedRole.UserId == user.Id
            select new { permission.Key, grant.Scope }).Distinct().ToListAsync(token);
        return new CurrentUserResponse(user.Id, employee?.Name ?? user.UserName ?? string.Empty, employee?.DepartmentId,
            roles.Order(StringComparer.Ordinal).ToArray(), grants.OrderBy(grant => grant.Key, StringComparer.Ordinal)
                .ThenBy(grant => grant.Scope)
                .Select(grant => new PermissionGrantResponse(grant.Key, grant.Scope.ToString())).ToArray(),
            user.MustChangePassword);
    }

    internal async Task<bool> ChangePasswordAsync(HttpContext context, ChangePasswordRequest request)
    {
        var user = await users.GetUserAsync(context.User);
        if (user is null)
        {
            return false;
        }

        user.MustChangePassword = false;
        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            return false;
        }

        await audit.RecordAsync("auth.password.change", user.Id, context.TraceIdentifier, context.RequestAborted);
        await LogoutAsync(context);
        return true;
    }

    internal async Task LogoutAsync(HttpContext context)
    {
        if (TryGetSession(context.User, out var userId, out var sessionId))
        {
            await sessions.RevokeAsync(userId, sessionId, context.RequestAborted);
            await audit.RecordAsync("auth.logout", userId, context.TraceIdentifier, context.RequestAborted);
        }

        await context.SignOutAsync(IdentityConstants.ApplicationScheme);
        context.User = new ClaimsPrincipal(new ClaimsIdentity());
    }

    internal static bool TryGetSession(ClaimsPrincipal? principal, out Guid userId, out Guid sessionId)
    {
        var hasUser = Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
        var hasSession = Guid.TryParse(principal?.FindFirstValue(SessionClaim), out sessionId);
        return hasUser && hasSession;
    }
}
