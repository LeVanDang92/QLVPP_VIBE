using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Auth;

public sealed record ConfirmEmailRequest(Guid UserId, [Required, StringLength(4096)] string Token);
