namespace OfficeSupply.Domain.Inventory;

public enum StockMovementType
{
    Receipt = 1,
    TransferOut,
    TransferIn,
    Issue,
    StocktakeAdjustment,
    Reversal
}
