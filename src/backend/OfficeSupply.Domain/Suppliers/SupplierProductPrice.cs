namespace OfficeSupply.Domain.Suppliers;

public sealed class SupplierProductPrice
{
    private SupplierProductPrice() { }

    public SupplierProductPrice(Guid supplierId, Guid productId, Guid? quotationItemId,
        decimal unitPrice, string currency, DateOnly effectiveFrom, DateTimeOffset now, Guid actor)
    {
        if (supplierId == Guid.Empty || productId == Guid.Empty || quotationItemId == Guid.Empty ||
            currency != QuotationDraft.DefaultCurrency || !QuotationDraft.IsValidUnitPrice(unitPrice))
            throw new ArgumentException("Invalid supplier price.");
        Id = Guid.CreateVersion7();
        SupplierId = supplierId;
        ProductId = productId;
        QuotationItemId = quotationItemId;
        UnitPrice = unitPrice;
        Currency = currency;
        EffectiveFrom = effectiveFrom;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public Guid SupplierId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? QuotationItemId { get; private set; }
    public decimal UnitPrice { get; private set; }
    public string Currency { get; private set; } = QuotationDraft.DefaultCurrency;
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public void CloseAt(DateOnly effectiveTo, DateTimeOffset now, Guid actor)
    {
        if (effectiveTo <= EffectiveFrom || EffectiveTo is { } end && effectiveTo >= end)
            throw new ArgumentOutOfRangeException(nameof(effectiveTo), "The transition must shorten the effective period.");
        EffectiveTo = effectiveTo;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }
}
