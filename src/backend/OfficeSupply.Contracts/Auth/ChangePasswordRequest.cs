using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Auth;

public sealed record ChangePasswordRequest(
    [Required, StringLength(256)] string CurrentPassword,
    [Required, StringLength(256, MinimumLength = 12)] string NewPassword);
