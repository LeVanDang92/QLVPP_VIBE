namespace OfficeSupply.Domain.Procurement;

public sealed class PurchaseAllocation
{
    private PurchaseAllocation() { }

    internal PurchaseAllocation(Guid itemId, Guid demandId, decimal quantity, DateTimeOffset now, Guid actor)
    {
        if (itemId == Guid.Empty || demandId == Guid.Empty || !RequisitionQuantity.IsValid(quantity))
            throw new ArgumentException("Invalid purchase allocation.");
        Id = Guid.CreateVersion7();
        PurchaseOrderItemId = itemId;
        RequisitionItemId = demandId;
        Quantity = quantity;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public Guid PurchaseOrderItemId { get; private set; }
    public Guid RequisitionItemId { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal ReceivedQuantity { get; private set; }
    public decimal CancelledQuantity { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    internal decimal Outstanding => Quantity - ReceivedQuantity - CancelledQuantity;

    internal bool HasConsistentCounters => RequisitionQuantity.IsValid(Quantity) &&
        (ReceivedQuantity == 0m || RequisitionQuantity.IsValid(ReceivedQuantity)) &&
        (CancelledQuantity == 0m || RequisitionQuantity.IsValid(CancelledQuantity)) &&
        ReceivedQuantity + CancelledQuantity <= Quantity;

    internal void ReleaseForCancellation(DateTimeOffset now, Guid actor)
    {
        if (!HasConsistentCounters || ReceivedQuantity != 0m)
            throw new InvalidOperationException("Only an unreceived allocation with consistent counters can be released.");
        if (Outstanding == 0m) return;

        CancelledQuantity += Outstanding;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }

    internal void SetDraftQuantity(decimal quantity, DateTimeOffset now, Guid actor)
    {
        if (!RequisitionQuantity.IsValid(quantity) || ReceivedQuantity != 0 || CancelledQuantity != 0)
            throw new InvalidOperationException("The allocation cannot be edited as a draft.");
        if (Quantity == quantity) return;
        Quantity = quantity;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }
}
