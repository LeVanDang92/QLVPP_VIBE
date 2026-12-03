using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Suppliers;

public sealed class Quotation
{
    private readonly List<QuotationItem> _items = [];
    private Quotation() { }

    public Quotation(string number, QuotationDraft draft, DateTimeOffset now, Guid actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        draft = Validate(draft);
        Id = Guid.CreateVersion7();
        Number = number;
        Status = QuotationStatus.Draft;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
        ApplyHeader(draft);
        _items.AddRange(draft.Lines.Select(line => new QuotationItem(Id, line, now, actor)));
    }

    public Guid Id { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public Guid SupplierId { get; private set; }
    public QuotationStatus Status { get; private set; }
    public DateOnly ValidUntil { get; private set; }
    public string Currency { get; private set; } = QuotationDraft.DefaultCurrency;
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public IReadOnlyCollection<QuotationItem> Items => _items.AsReadOnly();

    public bool CanApply(QuotationAction action) => Status == Transition(action).From;

    public static bool RequiresCurrentEligibility(QuotationAction action) =>
        action is QuotationAction.Submit or QuotationAction.Accept;

    public QuotationActionError? Apply(QuotationAction action, DateOnly businessDate, DateTimeOffset now, Guid actor)
    {
        var transition = Transition(action);
        if (Status != transition.From) return QuotationActionError.InvalidState;
        if (RequiresCurrentEligibility(action))
        {
            if (Currency != QuotationDraft.DefaultCurrency || _items.Count == 0 || _items.Any(item =>
                    !RequisitionQuantity.IsValid(item.Quantity) || !QuotationDraft.IsValidUnitPrice(item.UnitPrice)))
                return QuotationActionError.Incomplete;
            if (businessDate > ValidUntil) return QuotationActionError.Expired;
        }

        Status = transition.To;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
        return null;
    }

    private static (QuotationStatus From, QuotationStatus To) Transition(QuotationAction action) => action switch
    {
        QuotationAction.Submit => (QuotationStatus.Draft, QuotationStatus.Submitted),
        QuotationAction.Accept => (QuotationStatus.Submitted, QuotationStatus.Accepted),
        QuotationAction.Reject => (QuotationStatus.Submitted, QuotationStatus.Rejected),
        QuotationAction.Cancel => (QuotationStatus.Draft, QuotationStatus.Cancelled),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    public IReadOnlyList<QuotationItem> ReplaceDraft(QuotationDraft draft, DateTimeOffset now, Guid actor)
    {
        if (Status != QuotationStatus.Draft) throw new InvalidOperationException("Only draft quotations can be changed.");
        draft = Validate(draft);
        var current = _items.ToDictionary(line => line.ProductId);
        if (draft.Lines.Any(line => current.TryGetValue(line.ProductId, out var old) && old.UnitOfMeasureId != line.UnitOfMeasureId))
            throw new ArgumentException("An existing quotation line must keep its base unit.", nameof(draft));

        var desiredIds = draft.Lines.Select(line => line.ProductId).ToHashSet();
        var removed = _items.Where(line => !desiredIds.Contains(line.ProductId)).ToArray();
        _items.RemoveAll(line => !desiredIds.Contains(line.ProductId));
        foreach (var line in draft.Lines)
        {
            if (current.TryGetValue(line.ProductId, out var item))
                item.Update(line, now, actor);
            else
                _items.Add(new QuotationItem(Id, line, now, actor));
        }

        ApplyHeader(draft);
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
        return removed;
    }

    private void ApplyHeader(QuotationDraft draft)
    {
        SupplierId = draft.SupplierId;
        ValidUntil = draft.ValidUntil;
        Currency = draft.Currency ?? QuotationDraft.DefaultCurrency;
        Notes = draft.Notes;
    }

    private static QuotationDraft Validate(QuotationDraft draft)
    {
        draft = draft.Normalize();
        if (draft.Lines.Any(line => line.UnitOfMeasureId == Guid.Empty))
            throw new ArgumentException("Every quotation line requires its base unit.", nameof(draft));
        return draft;
    }
}
