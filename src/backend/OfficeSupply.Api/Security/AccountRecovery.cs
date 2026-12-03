using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using OfficeSupply.Application.Identity;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Infrastructure.Email;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.Security;

public sealed class AccountRecovery(
    UserManager<ApplicationUser> users,
    IAccountEmailSender mail,
    EmailConfiguration settings,
    IMemoryCache cache)
{
    internal const string RateLimitPolicy = "AccountRecovery";
    internal bool DeliveryEnabled => settings.EnableDelivery;

    internal async Task DeliverAsync(string email, CancellationToken cancellationToken)
    {
        if (!settings.EnableDelivery)
        {
            return;
        }

        if (!Uri.TryCreate(settings.PublicBaseUrl, UriKind.Absolute, out var site) ||
            site.Scheme != Uri.UriSchemeHttps || site.Host.Length == 0 || site.UserInfo.Length != 0 ||
            site.Query.Length != 0 || site.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Account recovery requires a configured HTTPS public base URL.");
        }

        var user = await users.FindByEmailAsync(email);
        if (user is not { IsActive: true, Email: not null })
        {
            return;
        }

        var cooldownKey = (nameof(AccountRecovery), user.Id, user.EmailConfirmed);
        if (cache.TryGetValue(cooldownKey, out _))
        {
            return;
        }

        var token = user.EmailConfirmed
            ? await users.GeneratePasswordResetTokenAsync(user)
            : await users.GenerateEmailConfirmationTokenAsync(user);
        var route = user.EmailConfirmed ? "reset-password" : "confirm-email";
        var url = new Uri(site.AbsoluteUri.TrimEnd('/') + "/" + route);
        var urlToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = $"{url.AbsoluteUri}#userId={user.Id:D}&token={urlToken}";
        var subject = user.EmailConfirmed ? "QLVPP - Đặt lại mật khẩu" : "QLVPP - Xác nhận email";
        await mail.SendAsync(user.Email, subject, $"Mở liên kết sau trong vòng một giờ:\n{link}", cancellationToken);
        cache.Set(cooldownKey, true, TimeSpan.FromMinutes(2));
    }

    internal async Task<bool> ConfirmAsync(ConfirmEmailRequest request)
    {
        var token = DecodeToken(request.Token);
        if (token is null)
        {
            return false;
        }

        var user = await users.FindByIdAsync(request.UserId.ToString());
        return user is { IsActive: true, EmailConfirmed: false } &&
            (await users.ConfirmEmailAsync(user, token)).Succeeded;
    }

    internal async Task<bool> ResetAsync(ResetPasswordRequest request)
    {
        var token = DecodeToken(request.Token);
        if (token is null)
        {
            return false;
        }

        var user = await users.FindByIdAsync(request.UserId.ToString());
        return user is { IsActive: true, EmailConfirmed: true } &&
            (await users.ResetPasswordAsync(user, token, request.NewPassword)).Succeeded;
    }

    private static string? DecodeToken(string token)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
