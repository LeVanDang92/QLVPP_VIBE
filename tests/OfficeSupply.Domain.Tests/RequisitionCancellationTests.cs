using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Tests;

public sealed class RequisitionCancellationTests
{
    [Theory]
    [InlineData(RequisitionStatus.Draft)]
    [InlineData(RequisitionStatus.Returned)]
    [InlineData(RequisitionStatus.Approved)]
    public void Cancel_EligibleOwner_PreservesDocumentAndCreatesHistory(RequisitionStatus source)
    {
        var now = DateTimeOffset.UtcNow;
        var request = InState(source, now);
        var item = Assert.Single(request.Items);
        var submitted = request.SubmittedAt;
        var assignee = request.AssignedApproverId;
        Assert.Throws<InvalidOperationException>(() => request.Cancel(Guid.NewGuid(), "wrong requester", now));
        Assert.Throws<ArgumentException>(() => request.Cancel(request.RequestedBy, " ", now));
        Assert.Throws<ArgumentOutOfRangeException>(() => request.Cancel(request.RequestedBy, new string('x', 1001), now));

        var history = request.Cancel(request.RequestedBy, "  Không cần  ", now.ToOffset(TimeSpan.FromHours(7)));

        Assert.Equal("REQ-202611-000001", request.Number);
        Assert.Same(item, Assert.Single(request.Items));
        Assert.Equal(3.250m, item.Quantity);
        Assert.Equal(assignee, request.AssignedApproverId);
        Assert.Equal(submitted, request.SubmittedAt);
        Assert.Equal(source, history.FromStatus);
        Assert.Equal(RequisitionStatus.Cancelled, history.ToStatus);
        Assert.Equal(RequisitionStatus.Cancelled, request.Status);
        Assert.Equal("Không cần", history.Reason);
        Assert.Equal(TimeSpan.Zero, history.OccurredAt.Offset);
        Assert.Throws<InvalidOperationException>(() => request.Cancel(request.RequestedBy, "again", now));
        Assert.Throws<InvalidOperationException>(() => request.Submit(request.RequestedBy, Guid.NewGuid(), now));
        Assert.Throws<InvalidOperationException>(() => request.ReplaceDraft(null, [], now, request.RequestedBy));
    }

    [Theory]
    [InlineData(RequisitionStatus.PendingApproval)]
    [InlineData(RequisitionStatus.Rejected)]
    public void Cancel_IneligibleState_KeepsStatus(RequisitionStatus state)
    {
        var now = DateTimeOffset.UtcNow;
        var request = InState(state, now);
        Assert.Throws<InvalidOperationException>(() => request.Cancel(request.RequestedBy, "test", now));
        Assert.Equal(state, request.Status);
    }

    private static Requisition InState(RequisitionStatus state, DateTimeOffset now)
    {
        var request = new Requisition("REQ-202611-000001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            [new(Guid.NewGuid(), Guid.NewGuid(), 3.250m, null)], now);
        var manager = Guid.NewGuid();
        if (state != RequisitionStatus.Draft) request.Submit(request.RequestedBy, manager, now);
        if (state == RequisitionStatus.Approved) request.Approve(manager, null, now);
        if (state == RequisitionStatus.Returned) request.ReturnForCorrection(manager, "Sửa", now);
        if (state == RequisitionStatus.Rejected) request.Reject(manager, "Sai", now);
        return request;
    }
}
