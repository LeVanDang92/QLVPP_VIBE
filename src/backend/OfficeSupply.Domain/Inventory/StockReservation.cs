using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Inventory;

public sealed class StockReservation
{
    private StockReservation() { }

    public StockReservation(Guid requisitionItemId, Guid warehouseId, decimal quantity, DateTimeOffset createdAt, Guid actor)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(requisitionItemId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(warehouseId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(actor, Guid.Empty);
        if (!RequisitionQuantity.IsValid(quantity))
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive and fit decimal(18,3).");
        }

        Id = Guid.CreateVersion7();
        RequisitionItemId = requisitionItemId;
        WarehouseId = warehouseId;
        Quantity = quantity;
        CreatedAt = createdAt.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public Guid RequisitionItemId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal ConsumedQuantity { get; private set; }
    public decimal ReleasedQuantity { get; private set; }
    public decimal ActiveHeld => Quantity - ConsumedQuantity - ReleasedQuantity;
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public void ReleaseAll(DateTimeOffset now, Guid actor)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(actor, Guid.Empty);
        var quantity = ActiveHeld;
        if (!RequisitionQuantity.IsValid(quantity))
            throw new InvalidOperationException("The reservation must have an exact positive held quantity.");

        ReleasedQuantity += quantity;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }
}
