namespace OfficeSupply.Application.Features.Inventory;

public sealed class InventoryPostingException(string code, string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public const string SourceConflict = "STOCK_MOVEMENT_SOURCE_CONFLICT";
    public const string MissingReference = "STOCK_REFERENCE_NOT_FOUND";
    public const string Backdated = "STOCK_MOVEMENT_BACKDATED";
    public const string InsufficientStock = "INSUFFICIENT_STOCK";
    public const string QuantityOverflow = "STOCK_QUANTITY_OVERFLOW";
    public const string MissingBalanceProjection = "STOCK_BALANCE_PROJECTION_MISSING";

    public string Code { get; } = code;
}
