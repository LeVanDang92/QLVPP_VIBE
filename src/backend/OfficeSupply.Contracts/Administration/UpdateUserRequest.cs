using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record UpdateUserRequest([Required, StringLength(256)] string Name,
    [Required, StringLength(256), EmailAddress] string Email, Guid? EmployeeId);
