namespace OfficeSupply.Domain.Suppliers;

public sealed class QuotationItem
{
    private QuotationItem() { }

    internal QuotationItem(Guid quotationId, QuotationLine line, DateTimeOffset now, Guid actor)
    {
        Id = Guid.CreateVersion7();
        QuotationId = quotationId;
        ProductId = line.ProductId;
        UnitOfMeasureId = line.UnitOfMeasureId;
        Quantity = line.Quantity;
        UnitPrice = line.UnitPrice;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public Guid QuotationId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid UnitOfMeasureId { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    internal void Update(QuotationLine line, DateTimeOffset now, Guid actor)
    {
        if (Quantity == line.Quantity && UnitPrice == line.UnitPrice) return;
        Quantity = line.Quantity;
        UnitPrice = line.UnitPrice;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }
}
