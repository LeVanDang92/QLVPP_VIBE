namespace OfficeSupply.Domain.Procurement;

public sealed class ApprovalAction
{
    private ApprovalAction() { }

    public ApprovalAction(Requisition submitted, string? reason)
        : this(submitted.Id, submitted.RequestedBy, RequisitionStatus.Draft, RequisitionStatus.PendingApproval,
            reason, submitted.SubmittedAt.GetValueOrDefault())
    {
        if (submitted.Status != RequisitionStatus.PendingApproval || submitted.SubmittedAt is null)
        {
            throw new ArgumentException("A submission history entry requires a submitted requisition.", nameof(submitted));
        }
    }

    internal ApprovalAction(Guid requisitionId, Guid actorId, RequisitionStatus fromStatus,
        RequisitionStatus toStatus, string? reason, DateTimeOffset occurredAt)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reason?.Length ?? 0, 1000);
        Id = Guid.CreateVersion7();
        RequisitionId = requisitionId;
        ActorId = actorId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Reason = reason;
        OccurredAt = occurredAt.ToUniversalTime();
        CreatedAt = OccurredAt;
        CreatedBy = ActorId;
    }

    public Guid Id { get; private set; }
    public Guid RequisitionId { get; private set; }
    public Guid ActorId { get; private set; }
    public RequisitionStatus FromStatus { get; private set; }
    public RequisitionStatus ToStatus { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedBy { get; private set; }
}
