using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record CreateUserRequest(
    [Required, StringLength(256)] string Name,
    [Required, StringLength(256), EmailAddress] string Email,
    [Required, StringLength(128, MinimumLength = 12)] string InitialPassword,
    Guid? EmployeeId);
