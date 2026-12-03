namespace OfficeSupply.Domain.Inventory;

public sealed class StockBalance
{
    private const decimal MaximumQuantity = 999999999999999.999m;

    internal StockBalance(Guid warehouseId, Guid productId, decimal onHand, decimal reserved,
        DateTimeOffset createdAt, Guid? createdBy)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(warehouseId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(productId, Guid.Empty);
        ValidateQuantity(onHand, nameof(onHand));
        ValidateQuantity(reserved, nameof(reserved));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reserved, onHand);

        WarehouseId = warehouseId;
        ProductId = productId;
        OnHand = onHand;
        Reserved = reserved;
        CreatedAt = createdAt.ToUniversalTime();
        CreatedBy = createdBy;
    }

    public Guid WarehouseId { get; }
    public Guid ProductId { get; }
    public decimal OnHand { get; private set; }
    public decimal Reserved { get; private set; }
    public decimal Available => OnHand - Reserved;
    public DateTimeOffset CreatedAt { get; }
    public Guid? CreatedBy { get; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public static StockBalance CreateZero(Guid warehouseId, Guid productId, DateTimeOffset now, Guid? actor) =>
        new(warehouseId, productId, 0m, 0m, now, actor);

    public void Reserve(decimal quantity, DateTimeOffset now, Guid actor)
    {
        ValidateQuantity(quantity, nameof(quantity));
        ArgumentOutOfRangeException.ThrowIfZero(quantity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantity, Available);
        ArgumentOutOfRangeException.ThrowIfEqual(actor, Guid.Empty);
        Reserved += quantity;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }

    public StockBalance WithPhysicalMovement(StockMovement movement, DateTimeOffset postedAt)
    {
        ArgumentNullException.ThrowIfNull(movement);
        if (movement.WarehouseId != WarehouseId || movement.ProductId != ProductId)
        {
            throw new ArgumentException("The movement must match this balance's warehouse and product.", nameof(movement));
        }

        return new StockBalance(WarehouseId, ProductId, OnHand + movement.QuantityDelta, Reserved, CreatedAt, CreatedBy)
        {
            UpdatedAt = postedAt.ToUniversalTime(),
            UpdatedBy = movement.CreatedBy
        };
    }

    public void ReleaseReserved(decimal quantity, DateTimeOffset now, Guid actor)
    {
        ValidateQuantity(quantity, nameof(quantity));
        ArgumentOutOfRangeException.ThrowIfZero(quantity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantity, Reserved);
        ArgumentOutOfRangeException.ThrowIfEqual(actor, Guid.Empty);
        Reserved -= quantity;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }

    private static void ValidateQuantity(decimal quantity, string parameterName)
    {
        var scale = (decimal.GetBits(quantity)[3] >> 16) & 0xFF;
        if (quantity < 0m || quantity > MaximumQuantity || scale > 3)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Quantity must be nonnegative and fit decimal(18,3).");
        }
    }
}
