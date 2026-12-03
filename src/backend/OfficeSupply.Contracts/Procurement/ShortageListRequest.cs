using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public sealed class ShortageListRequest
{
    public Guid? CycleId { get; init; }
    public Guid? DepartmentId { get; init; }
    public Guid? ProductId { get; init; }
    public Guid? RequisitionId { get; init; }

    [RegularExpression("^(shortage|covered|all)$")]
    public string ShortageStatus { get; init; } = "shortage";

    [RegularExpression("^-?requisitionNumber$")]
    public string Sort { get; init; } = "requisitionNumber";

    [Range(1, 1000000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;
}
