using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Tests;

public sealed class RequisitionSubmissionTests
{
    [Fact]
    public void Submit_ValidDraft_FreezesItemsAndKeepsIdentity()
    {
        var draft = NewDraft();
        var item = Assert.Single(draft.Items);
        var approver = Guid.NewGuid();
        var localTime = new DateTimeOffset(2026, 11, 30, 16, 55, 0, TimeSpan.FromHours(7));

        draft.Submit(draft.RequestedBy, approver, localTime);

        Assert.Equal(RequisitionStatus.PendingApproval, draft.Status);
        Assert.Equal(approver, draft.AssignedApproverId);
        Assert.Equal(localTime.ToUniversalTime(), draft.SubmittedAt);
        Assert.Equal(TimeSpan.Zero, draft.SubmittedAt?.Offset);
        Assert.Equal("REQ-202611-000001", draft.Number);
        Assert.Same(item, Assert.Single(draft.Items));
        Assert.Equal(2.375m, item.Quantity);
        Assert.Throws<InvalidOperationException>(() => draft.ReplaceDraft(null, [], localTime, draft.RequestedBy));
        Assert.Throws<InvalidOperationException>(() => draft.Submit(draft.RequestedBy, approver, localTime));
    }

    [Fact]
    public void Submit_WrongRequesterAndSelfAssignment_KeepDraftUnchanged()
    {
        var draft = NewDraft();
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<InvalidOperationException>(() => draft.Submit(Guid.NewGuid(), Guid.NewGuid(), now));
        Assert.Throws<ArgumentException>(() => draft.Submit(draft.RequestedBy, draft.RequestedBy, now));
        Assert.Throws<ArgumentException>(() => draft.Submit(draft.RequestedBy, Guid.Empty, now));
        Assert.Equal(RequisitionStatus.Draft, draft.Status);
        Assert.Null(draft.AssignedApproverId);
        Assert.Null(draft.SubmittedAt);
    }

    private static Requisition NewDraft() => new("REQ-202611-000001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
        [new(Guid.NewGuid(), Guid.NewGuid(), 2.375m, null)], DateTimeOffset.UtcNow);
}
