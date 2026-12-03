using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public sealed class RequisitionListRequest
{
    [Range(1, 1_000_000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [StringLength(50)]
    public string? Search { get; init; }

    [RegularExpression("^(createdAt|-createdAt|number|-number)$")]
    public string Sort { get; init; } = "-createdAt";

    [RegularExpression("^(Draft|PendingApproval|Approved|Rejected|Returned|Cancelled|PartiallyFulfilled|Fulfilled)$")]
    public string? Status { get; init; }

    public Guid? CycleId { get; init; }
    public Guid? DepartmentId { get; init; }
    public bool Mine { get; init; }
    public bool AssignedToMe { get; init; }
}
