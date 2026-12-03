using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record EmployeeRequest([Required, StringLength(50)] string Code,
    [Required, StringLength(200)] string Name, [Required, StringLength(256), EmailAddress] string Email, Guid DepartmentId);
