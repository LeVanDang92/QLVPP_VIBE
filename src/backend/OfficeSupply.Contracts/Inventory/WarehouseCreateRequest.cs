using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Inventory;

public sealed record WarehouseCreateRequest([Required, StringLength(50)] string Code, [Required, StringLength(200)] string Name,
    Guid? DepartmentId);
