namespace OfficeSupply.Domain.Procurement;

public sealed class PurchaseOrderItem
{
    private readonly List<PurchaseAllocation> _allocations = [];
    private PurchaseOrderItem() { }

    internal PurchaseOrderItem(Guid purchaseOrderId, PurchaseOrderLine line, DateTimeOffset now, Guid? actor)
    {
        Id = Guid.CreateVersion7();
        PurchaseOrderId = purchaseOrderId;
        ProductId = line.ProductId;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
        Apply(line);
    }

    public Guid Id { get; private set; }
    public Guid PurchaseOrderId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public Guid? QuotationItemId { get; private set; }
    public Guid? PriceId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public IReadOnlyCollection<PurchaseAllocation> Allocations => _allocations.AsReadOnly();

    internal void ValidateDraftAllocations(IReadOnlyList<PurchaseAllocationLine> lines)
    {
        if (lines.Any(line => line.RequisitionItemId == Guid.Empty || !RequisitionQuantity.IsValid(line.Quantity)) ||
            lines.Select(line => line.RequisitionItemId).Distinct().Count() != lines.Count ||
            lines.Sum(line => line.Quantity) != Quantity ||
            _allocations.Any(row => row.ReceivedQuantity != 0 || row.CancelledQuantity != 0))
            throw new InvalidOperationException("Invalid draft allocation set.");
    }

    internal IReadOnlyList<PurchaseAllocation> ReplaceDraftAllocations(
        IReadOnlyList<PurchaseAllocationLine> lines, DateTimeOffset now, Guid actor)
    {
        var existing = _allocations.ToDictionary(row => row.RequisitionItemId);
        var demand = lines.Select(line => line.RequisitionItemId).ToHashSet();
        var removed = _allocations.Where(row => !demand.Contains(row.RequisitionItemId)).ToArray();
        _allocations.RemoveAll(row => !demand.Contains(row.RequisitionItemId));
        foreach (var line in lines)
        {
            if (existing.TryGetValue(line.RequisitionItemId, out var row)) row.SetDraftQuantity(line.Quantity, now, actor);
            else _allocations.Add(new PurchaseAllocation(Id, line.RequisitionItemId, line.Quantity, now, actor));
        }
        return removed;
    }

    internal bool ApplyDraftLine(PurchaseOrderLine line, DateTimeOffset now, Guid? actor)
    {
        if (Quantity == line.Quantity && UnitPrice == line.UnitPrice && QuotationItemId == line.QuotationItemId && PriceId == line.PriceId)
            return false;

        Apply(line);
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
        return true;
    }

    private void Apply(PurchaseOrderLine line)
    {
        Quantity = line.Quantity;
        UnitPrice = line.UnitPrice;
        QuotationItemId = line.QuotationItemId;
        PriceId = line.PriceId;
    }
}
