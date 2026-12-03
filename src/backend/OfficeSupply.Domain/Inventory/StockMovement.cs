namespace OfficeSupply.Domain.Inventory;

public sealed class StockMovement
{
    private const decimal MaximumQuantity = 999999999999999.999m;

    private StockMovement() { }

    public StockMovement(Guid warehouseId, Guid productId, StockMovementType movementType,
        decimal quantityDelta, DateTimeOffset occurredAt, StockMovementSourceType sourceType,
        Guid sourceId, Guid sourceItemId, StockMovementLeg leg, Guid? reversesMovementId,
        DateTimeOffset createdAt, Guid? createdBy)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(warehouseId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(productId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(sourceId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(sourceItemId, Guid.Empty);
        if (reversesMovementId == Guid.Empty)
        {
            throw new ArgumentOutOfRangeException(nameof(reversesMovementId));
        }

        var scale = (decimal.GetBits(quantityDelta)[3] >> 16) & 0xFF;
        if (quantityDelta == 0m || quantityDelta < -MaximumQuantity || quantityDelta > MaximumQuantity || scale > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityDelta), "A movement delta must be nonzero and fit decimal(18,3).");
        }

        if ((movementType is StockMovementType.Receipt or StockMovementType.TransferIn && quantityDelta < 0m) ||
            (movementType is StockMovementType.Issue or StockMovementType.TransferOut && quantityDelta > 0m))
        {
            throw new ArgumentOutOfRangeException(nameof(quantityDelta), "The delta has an invalid sign for this movement type.");
        }

        var validSource = (movementType, sourceType, leg) switch
        {
            (StockMovementType.Receipt, StockMovementSourceType.GoodsReceipt, StockMovementLeg.Single)
                or (StockMovementType.Issue, StockMovementSourceType.StockIssue, StockMovementLeg.Single)
                or (StockMovementType.TransferOut, StockMovementSourceType.StockTransfer, StockMovementLeg.Source)
                or (StockMovementType.TransferIn, StockMovementSourceType.StockTransfer, StockMovementLeg.Destination)
                or (StockMovementType.StocktakeAdjustment, StockMovementSourceType.Stocktake, StockMovementLeg.Single) =>
                reversesMovementId is null,
            (StockMovementType.Reversal, StockMovementSourceType.StockTransfer,
                StockMovementLeg.ReverseSource or StockMovementLeg.ReverseDestination)
                or (StockMovementType.Reversal,
                    StockMovementSourceType.GoodsReceipt or StockMovementSourceType.StockIssue or StockMovementSourceType.Stocktake,
                    StockMovementLeg.ReverseSingle) => reversesMovementId.HasValue,
            _ => false
        };
        if (!validSource)
        {
            throw new ArgumentException("The source type, leg and reversal reference must match the movement type.", nameof(leg));
        }

        Id = Guid.CreateVersion7();
        if (reversesMovementId == Id)
        {
            throw new ArgumentOutOfRangeException(nameof(reversesMovementId), "A movement cannot reverse itself.");
        }

        WarehouseId = warehouseId;
        ProductId = productId;
        MovementType = movementType;
        QuantityDelta = quantityDelta;
        OccurredAt = occurredAt.ToUniversalTime();
        SourceType = sourceType;
        SourceId = sourceId;
        SourceItemId = sourceItemId;
        Leg = leg;
        ReversesMovementId = reversesMovementId;
        CreatedAt = createdAt.ToUniversalTime();
        CreatedBy = createdBy;
    }

    public Guid Id { get; private set; }
    public Guid WarehouseId { get; private set; }
    public Guid ProductId { get; private set; }
    public StockMovementType MovementType { get; private set; }
    public decimal QuantityDelta { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public StockMovementSourceType SourceType { get; private set; }
    public Guid SourceId { get; private set; }
    public Guid SourceItemId { get; private set; }
    public StockMovementLeg Leg { get; private set; }
    public Guid? ReversesMovementId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
}
