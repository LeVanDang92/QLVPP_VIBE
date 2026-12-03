namespace OfficeSupply.Domain.Procurement;

public sealed class PurchaseOrder
{
    private readonly List<PurchaseOrderItem> _items = [];
    private PurchaseOrder() { }

    internal PurchaseOrder(string number, PurchaseOrderDraft draft, DateTimeOffset now, Guid? actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        var currency = draft.Currency?.Trim().ToUpperInvariant() ?? PurchaseOrderMoney.Currency;
        var notes = string.IsNullOrWhiteSpace(draft.Notes) ? null : draft.Notes.Trim();
        if (number.Length > 30 || draft.SupplierId == Guid.Empty || draft.WarehouseId == Guid.Empty ||
            currency != PurchaseOrderMoney.Currency || notes?.Length > 1000)
            throw new ArgumentException("Invalid purchase order draft header.", nameof(draft));
        ValidateLines(draft.Items);

        Id = Guid.CreateVersion7();
        Number = number;
        SupplierId = draft.SupplierId;
        WarehouseId = draft.WarehouseId;
        Status = PurchaseOrderStatus.Draft;
        Currency = currency;
        ExpectedDate = draft.ExpectedDate;
        Notes = notes;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
        _items.AddRange(draft.Items.Select(line => new PurchaseOrderItem(Id, line, now, actor)));
    }

    public Guid Id { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public Guid SupplierId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public PurchaseOrderStatus Status { get; private set; }
    public string Currency { get; private set; } = PurchaseOrderMoney.Currency;
    public DateTimeOffset? OrderedAt { get; private set; }
    public DateOnly? ExpectedDate { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public IReadOnlyCollection<PurchaseOrderItem> Items => _items.AsReadOnly();

    internal void Confirm(DateTimeOffset now, Guid actor)
    {
        if (Status != PurchaseOrderStatus.Draft || OrderedAt is not null || _items.Count == 0)
            throw new InvalidOperationException("Only a draft purchase order with items can be confirmed.");

        Status = PurchaseOrderStatus.Confirmed;
        OrderedAt = now.ToUniversalTime();
        UpdatedAt = OrderedAt;
        UpdatedBy = actor;
    }

    internal bool CanCancel => Status == PurchaseOrderStatus.Draft && OrderedAt is null ||
        Status == PurchaseOrderStatus.Confirmed && OrderedAt is not null;

    internal void Cancel(DateTimeOffset now, Guid actor)
    {
        if (!CanCancel)
            throw new InvalidOperationException("Only draft and confirmed purchase orders can be cancelled.");

        var allocations = _items.SelectMany(item => item.Allocations).ToArray();
        if (allocations.Any(row => !row.HasConsistentCounters || row.ReceivedQuantity != 0m ||
                (Status == PurchaseOrderStatus.Draft && row.CancelledQuantity != 0m)))
            throw new InvalidOperationException("The purchase order has ineligible allocation counters.");
        if (Status == PurchaseOrderStatus.Confirmed)
            foreach (var allocation in allocations) allocation.ReleaseForCancellation(now, actor);

        Status = PurchaseOrderStatus.Cancelled;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }

    internal IReadOnlyList<PurchaseAllocation> ReplaceDraftAllocations(
        IReadOnlyDictionary<Guid, IReadOnlyList<PurchaseAllocationLine>> allocations, DateTimeOffset now, Guid actor)
    {
        if (Status != PurchaseOrderStatus.Draft || OrderedAt is not null || _items.Count != allocations.Count ||
            _items.Any(item => !allocations.ContainsKey(item.ProductId)))
            throw new InvalidOperationException("Only a draft purchase order can replace a complete allocation set.");

        foreach (var item in _items) item.ValidateDraftAllocations(allocations[item.ProductId]);
        return _items.SelectMany(item => item.ReplaceDraftAllocations(allocations[item.ProductId], now, actor)).ToArray();
    }

    internal void UpdateDraftHeader(DateOnly? expectedDate, string? notes, DateTimeOffset now, Guid actor)
    {
        if (Status != PurchaseOrderStatus.Draft) throw new InvalidOperationException("Only a draft purchase order may change.");
        ExpectedDate = expectedDate;
        Notes = notes;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }

    internal (bool Changed, IReadOnlyList<PurchaseOrderItem> Removed) ReplaceDraftItems(
        IReadOnlyList<PurchaseOrderLine> lines, DateTimeOffset now, Guid? actor)
    {
        if (Status != PurchaseOrderStatus.Draft)
            throw new InvalidOperationException("Only a draft purchase order may change items.");
        ValidateLines(lines);

        var desired = lines.ToDictionary(line => line.ProductId);
        var existing = _items.ToDictionary(item => item.ProductId);
        var removed = _items.Where(item => !desired.ContainsKey(item.ProductId)).ToArray();
        var changed = _items.RemoveAll(item => !desired.ContainsKey(item.ProductId)) > 0;
        foreach (var line in lines)
        {
            if (existing.TryGetValue(line.ProductId, out var item))
                changed |= item.ApplyDraftLine(line, now, actor);
            else
            {
                _items.Add(new PurchaseOrderItem(Id, line, now, actor));
                changed = true;
            }
        }

        if (changed)
        {
            UpdatedAt = now.ToUniversalTime();
            UpdatedBy = actor;
        }
        return (changed, removed);
    }

    private static void ValidateLines(IReadOnlyList<PurchaseOrderLine> lines)
    {
        if (lines.Any(line => line.ProductId == Guid.Empty || line.QuotationItemId == Guid.Empty || line.PriceId == Guid.Empty) ||
            lines.Select(line => line.ProductId).Distinct().Count() != lines.Count)
            throw new ArgumentException("Invalid purchase order line references or duplicate products.", nameof(lines));
        _ = PurchaseOrderMoney.Total(lines);
    }
}
