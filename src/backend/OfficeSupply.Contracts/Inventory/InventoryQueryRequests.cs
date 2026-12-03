using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Inventory;

public class InventoryPageRequest
{
    [Range(1, 1000000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    public Guid? WarehouseId { get; init; }
}

public sealed class StockBalanceListRequest : InventoryPageRequest
{
    public Guid? DepartmentId { get; init; }
    public Guid? ProductId { get; init; }

    [RegularExpression("^-?code$")]
    public string Sort { get; init; } = "code";

    [StringLength(100)]
    public string? Search { get; init; }
}

public sealed class StockMovementListRequest : InventoryPageRequest
{
    public Guid? ProductId { get; init; }

    [RegularExpression("^-?occurredAt$")]
    public string Sort { get; init; } = "-occurredAt";

    [RegularExpression("^(Receipt|TransferOut|TransferIn|Issue|StocktakeAdjustment|Reversal)$")]
    public string? MovementType { get; init; }

    [RegularExpression(@"^\d{4}-\d{2}-\d{2}$")]
    public string? From { get; init; }

    [RegularExpression(@"^\d{4}-\d{2}-\d{2}$")]
    public string? To { get; init; }
}

public sealed class InventoryOptionsRequest : InventoryPageRequest
{
    [Required]
    [RegularExpression("^(warehouse|product)$")]
    public string? Kind { get; init; }

    [RegularExpression("^(balance|movement)$")]
    public string View { get; init; } = "balance";

    [StringLength(100)]
    public string? Search { get; init; }
}
