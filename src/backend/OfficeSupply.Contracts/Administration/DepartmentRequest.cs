using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record DepartmentRequest([Required, StringLength(50)] string Code,
    [Required, StringLength(200)] string Name);
