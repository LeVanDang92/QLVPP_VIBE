using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Inventory;

public sealed class WarehouseListRequest
{
    [Range(1, 1000000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [RegularExpression("^-?(code|name)$")]
    public string Sort { get; init; } = "code";

    [StringLength(100)]
    public string? Search { get; init; }

    public bool? IsActive { get; init; }
    public Guid? DepartmentId { get; init; }

    [RegularExpression("^(central|departmental)$")]
    public string? WarehouseKind { get; init; }
}
