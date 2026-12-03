using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Auth;

public sealed record LoginRequest(
    [Required, StringLength(256)] string UserName,
    [Required, StringLength(256)] string Password);
