using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Tests;

public sealed class ReturnedRequisitionTests
{
    [Fact]
    public void EditReturned_Requester_ClearsCurrentSubmissionAndPreservesItems()
    {
        var draft = NewDraft();
        var number = draft.Number;
        var item = Assert.Single(draft.Items);
        var manager = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        draft.Submit(draft.RequestedBy, manager, now);
        var decision = draft.ReturnForCorrection(manager, "Sửa số lượng", now);

        Assert.Throws<InvalidOperationException>(() => draft.EditReturned(manager, null, now));
        var reopened = draft.EditReturned(draft.RequestedBy, "  Chỉnh sửa  ", now.ToOffset(TimeSpan.FromHours(7)));

        Assert.Equal(RequisitionStatus.Draft, draft.Status);
        Assert.Null(draft.AssignedApproverId);
        Assert.Null(draft.SubmittedAt);
        Assert.Equal(number, draft.Number);
        Assert.Same(item, Assert.Single(draft.Items));
        Assert.Equal(2.500m, item.Quantity);
        Assert.Equal("Sửa số lượng", decision.Reason);
        Assert.Equal(RequisitionStatus.Returned, reopened.FromStatus);
        Assert.Equal(RequisitionStatus.Draft, reopened.ToStatus);
        Assert.Equal(draft.RequestedBy, reopened.ActorId);
        Assert.Equal("Chỉnh sửa", reopened.Reason);
        Assert.Equal(TimeSpan.Zero, reopened.OccurredAt.Offset);
    }

    [Theory]
    [InlineData(RequisitionStatus.Draft)]
    [InlineData(RequisitionStatus.PendingApproval)]
    [InlineData(RequisitionStatus.Approved)]
    [InlineData(RequisitionStatus.Rejected)]
    public void EditReturned_OtherStates_Rejects(RequisitionStatus state)
    {
        var draft = NewDraft();
        var manager = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        if (state != RequisitionStatus.Draft) draft.Submit(draft.RequestedBy, manager, now);
        if (state == RequisitionStatus.Approved) draft.Approve(manager, null, now);
        if (state == RequisitionStatus.Rejected) draft.Reject(manager, "Không hợp lệ", now);

        Assert.Throws<InvalidOperationException>(() => draft.EditReturned(draft.RequestedBy, null, now));
        Assert.Equal(state, draft.Status);
    }

    private static Requisition NewDraft() => new("REQ-202611-000001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
        [new(Guid.NewGuid(), Guid.NewGuid(), 2.500m, null)], DateTimeOffset.UtcNow);
}
