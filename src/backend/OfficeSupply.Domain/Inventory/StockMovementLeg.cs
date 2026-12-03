namespace OfficeSupply.Domain.Inventory;

public enum StockMovementLeg
{
    Single = 1,
    Source,
    Destination,
    ReverseSingle,
    ReverseSource,
    ReverseDestination
}
