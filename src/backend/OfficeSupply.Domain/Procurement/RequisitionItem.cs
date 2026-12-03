namespace OfficeSupply.Domain.Procurement;

public sealed class RequisitionItem
{
    private RequisitionItem() { }

    internal RequisitionItem(Guid requisitionId, RequisitionLine line, DateTimeOffset now, Guid actor)
    {
        Id = Guid.CreateVersion7();
        RequisitionId = requisitionId;
        ProductId = line.ProductId;
        UnitOfMeasureId = line.UnitOfMeasureId;
        Quantity = line.Quantity;
        Reason = line.Reason;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public Guid RequisitionId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid UnitOfMeasureId { get; private set; }
    public decimal Quantity { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    internal void Update(RequisitionLine line, DateTimeOffset now, Guid actor)
    {
        if (Quantity == line.Quantity && Reason == line.Reason)
        {
            return;
        }

        Quantity = line.Quantity;
        Reason = line.Reason;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }
}
