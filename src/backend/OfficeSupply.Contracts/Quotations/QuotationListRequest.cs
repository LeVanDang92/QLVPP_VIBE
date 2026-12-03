using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Quotations;

public sealed class QuotationListRequest
{
    [Range(1, 1000000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [StringLength(100)]
    public string? Search { get; init; }

    [RegularExpression("^(Draft|Submitted|Accepted|Rejected|Cancelled)$")]
    public string? Status { get; init; }
    public Guid? SupplierId { get; init; }
    public Guid? ProductId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
}
