using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public sealed class OrderCycleListRequest
{
    [Range(1, 1_000_000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [StringLength(50)]
    public string? Search { get; init; }

    [RegularExpression("^(code|-code|deadlineAt|-deadlineAt)$")]
    public string Sort { get; init; } = "-code";

    [RegularExpression("^(Draft|Open|Closed)$")]
    public string? Status { get; init; }
}
