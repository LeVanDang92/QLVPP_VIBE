using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Auth;

public sealed record ResetPasswordRequest(
    Guid UserId,
    [Required, StringLength(4096)] string Token,
    [Required, StringLength(256, MinimumLength = 12)] string NewPassword);
