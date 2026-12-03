namespace OfficeSupply.Domain.Procurement;

public sealed class Requisition
{
    private readonly List<RequisitionItem> _items = [];

    private Requisition() { }

    public Requisition(string number, Guid cycleId, Guid departmentId, Guid requestedBy, string? notes,
        IReadOnlyList<RequisitionLine> lines, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (number.Length > 30 || cycleId == Guid.Empty || departmentId == Guid.Empty || requestedBy == Guid.Empty)
        {
            throw new ArgumentException("A valid number, cycle, department and requester are required.");
        }

        Id = Guid.CreateVersion7();
        Number = number;
        CycleId = cycleId;
        DepartmentId = departmentId;
        RequestedBy = requestedBy;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = requestedBy;
        ApplyDraft(notes, lines, now, requestedBy);
    }

    public Guid Id { get; private set; }
    public string Number { get; private set; } = "";
    public Guid CycleId { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Guid RequestedBy { get; private set; }
    public Guid? AssignedApproverId { get; private set; }
    public RequisitionStatus Status { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public IReadOnlyCollection<RequisitionItem> Items => _items.AsReadOnly();

    public bool HasSubmittableContent() => _items.Count > 0 && Notes is not { Length: > 1000 } &&
        _items.Select(item => item.ProductId).Distinct().Count() == _items.Count &&
        _items.All(item => item.ProductId != Guid.Empty && item.UnitOfMeasureId != Guid.Empty &&
            RequisitionQuantity.IsValid(item.Quantity) && item.Reason is not { Length: > 1000 });

    public void Submit(Guid requesterId, Guid approverId, DateTimeOffset now)
    {
        if (Status != RequisitionStatus.Draft || requesterId != RequestedBy || !HasSubmittableContent())
        {
            throw new InvalidOperationException("Only the requester may submit a valid draft requisition.");
        }

        if (approverId == Guid.Empty || approverId == RequestedBy)
        {
            throw new ArgumentException("Submission requires a different assigned approver.", nameof(approverId));
        }

        Status = RequisitionStatus.PendingApproval;
        AssignedApproverId = approverId;
        SubmittedAt = now.ToUniversalTime();
        UpdatedAt = SubmittedAt;
        UpdatedBy = requesterId;
    }

    public ApprovalAction Approve(Guid actor, string? reason, DateTimeOffset now) =>
        Decide(actor, RequisitionStatus.Approved, reason, now);

    public ApprovalAction Reject(Guid actor, string? reason, DateTimeOffset now) =>
        Decide(actor, RequisitionStatus.Rejected, reason, now);

    public ApprovalAction ReturnForCorrection(Guid actor, string? reason, DateTimeOffset now) =>
        Decide(actor, RequisitionStatus.Returned, reason, now);

    public ApprovalAction EditReturned(Guid requester, string? reason, DateTimeOffset now)
    {
        if (Status != RequisitionStatus.Returned || requester != RequestedBy)
            throw new InvalidOperationException("Only the requester may reopen a returned requisition as a draft.");

        var action = new ApprovalAction(Id, requester, Status, RequisitionStatus.Draft,
            string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), now);
        Status = RequisitionStatus.Draft;
        AssignedApproverId = null;
        SubmittedAt = null;
        UpdatedAt = action.OccurredAt;
        UpdatedBy = requester;
        return action;
    }

    public bool CanCancel() => Status is RequisitionStatus.Draft or RequisitionStatus.Returned or RequisitionStatus.Approved;

    public ApprovalAction Cancel(Guid requester, string reason, DateTimeOffset now)
    {
        if (!CanCancel() || requester != RequestedBy)
            throw new InvalidOperationException("Only the requester may cancel an eligible requisition.");

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var action = new ApprovalAction(Id, requester, Status, RequisitionStatus.Cancelled, reason.Trim(), now);
        Status = RequisitionStatus.Cancelled;
        UpdatedAt = action.OccurredAt;
        UpdatedBy = requester;
        return action;
    }

    private ApprovalAction Decide(Guid actor, RequisitionStatus target, string? reason, DateTimeOffset now)
    {
        if (Status != RequisitionStatus.PendingApproval)
            throw new InvalidOperationException("Only a pending requisition can receive a decision.");
        if (actor == Guid.Empty || actor == RequestedBy || actor != AssignedApproverId)
            throw new ArgumentException("Only the assigned approver may decide a request from a different user.", nameof(actor));

        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason is { Length: > 1000 } || (target != RequisitionStatus.Approved && reason is null))
            throw new ArgumentException("Provide a valid decision reason.", nameof(reason));

        var action = new ApprovalAction(Id, actor, Status, target, reason, now);
        Status = target;
        UpdatedAt = action.OccurredAt;
        UpdatedBy = actor;
        return action;
    }

    public IReadOnlyList<RequisitionItem> ReplaceDraft(string? notes, IReadOnlyList<RequisitionLine> lines,
        DateTimeOffset now, Guid actor)
    {
        if (Status != RequisitionStatus.Draft || RequestedBy != actor)
        {
            throw new InvalidOperationException("Only the requester may change a draft requisition.");
        }

        var removed = ApplyDraft(notes, lines, now, actor);
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
        return removed;
    }

    private IReadOnlyList<RequisitionItem> ApplyDraft(string? notes, IReadOnlyList<RequisitionLine> lines,
        DateTimeOffset now, Guid actor)
    {
        var desired = lines.ToDictionary(line => line.ProductId);
        if (desired.Count == 0 || notes is { Length: > 1000 } || lines.Any(line =>
            line.ProductId == Guid.Empty || line.UnitOfMeasureId == Guid.Empty || !RequisitionQuantity.IsValid(line.Quantity) ||
            line.Reason is { Length: > 1000 }))
        {
            throw new ArgumentException("A draft requires valid item lines and notes.", nameof(lines));
        }

        var existing = _items.ToDictionary(item => item.ProductId);
        if (lines.Any(line => existing.TryGetValue(line.ProductId, out var item) && item.UnitOfMeasureId != line.UnitOfMeasureId))
        {
            throw new ArgumentException("The unit of a retained requisition item cannot be changed.", nameof(lines));
        }

        var removed = _items.Where(item => !desired.ContainsKey(item.ProductId)).ToArray();
        _items.RemoveAll(item => !desired.ContainsKey(item.ProductId));
        foreach (var line in lines)
        {
            if (existing.TryGetValue(line.ProductId, out var item))
            {
                item.Update(line, now, actor);
            }
            else
            {
                _items.Add(new RequisitionItem(Id, line, now, actor));
            }
        }

        Notes = notes;
        return removed;
    }
}
