namespace OfficeSupply.Domain.Inventory;

public enum StockMovementSourceType
{
    GoodsReceipt = 1,
    StockTransfer,
    StockIssue,
    Stocktake
}
