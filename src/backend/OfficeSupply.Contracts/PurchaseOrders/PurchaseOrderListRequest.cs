using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.PurchaseOrders;

public sealed class PurchaseOrderListRequest
{
    [Range(1, 1000000)]
    public int Page { get; init; } = 1;
    [Range(1, 100)]
    public int PageSize { get; init; } = 25;
    public Guid? SupplierId { get; init; }
    public Guid? WarehouseId { get; init; }
    public Guid? ProductId { get; init; }
    [RegularExpression("^(Draft|Confirmed|PartiallyReceived|Received|Closed|Cancelled)$")]
    public string? Status { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    [StringLength(100)]
    public string? Search { get; init; }
}
