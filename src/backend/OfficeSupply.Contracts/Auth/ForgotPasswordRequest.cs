using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Auth;

public sealed record ForgotPasswordRequest([Required, EmailAddress, StringLength(256)] string Email);
