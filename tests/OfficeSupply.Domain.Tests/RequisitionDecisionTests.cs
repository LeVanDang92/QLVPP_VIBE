using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Tests;

public sealed class RequisitionDecisionTests
{
    [Theory]
    [InlineData(RequisitionStatus.Approved, null)]
    [InlineData(RequisitionStatus.Rejected, "  Từ chối  ")]
    [InlineData(RequisitionStatus.Returned, "  Cần sửa  ")]
    public void Decide_PendingRequest_PreservesSubmittedContent(RequisitionStatus target, string? reason)
    {
        var requisition = Pending();
        var previous = requisition.SubmittedAt;
        var item = Assert.Single(requisition.Items);
        var assigned = requisition.AssignedApproverId.GetValueOrDefault();
        var now = new DateTimeOffset(2026, 11, 30, 16, 30, 0, TimeSpan.FromHours(7));
        var history = target switch
        {
            RequisitionStatus.Approved => requisition.Approve(assigned, reason, now),
            RequisitionStatus.Rejected => requisition.Reject(assigned, reason, now),
            _ => requisition.ReturnForCorrection(assigned, reason, now)
        };
        Assert.Equal(target, requisition.Status);
        Assert.Equal(assigned, requisition.AssignedApproverId);
        Assert.Equal(previous, requisition.SubmittedAt);
        Assert.Same(item, Assert.Single(requisition.Items));
        Assert.Equal(2.375m, item.Quantity);
        Assert.Equal(RequisitionStatus.PendingApproval, history.FromStatus);
        Assert.Equal(target, history.ToStatus);
        Assert.Equal(assigned, history.ActorId);
        Assert.Equal(reason?.Trim(), history.Reason);
        Assert.Equal(TimeSpan.Zero, history.OccurredAt.Offset);
        Assert.Throws<InvalidOperationException>(() => requisition.ReplaceDraft(null, [], now, requisition.RequestedBy));
        Assert.Throws<InvalidOperationException>(() => requisition.Approve(assigned, null, now));
    }

    [Fact]
    public void Decide_SelfAssignmentOrMissingReason_RejectsWithoutChanges()
    {
        var requisition = Pending();
        var assigned = requisition.AssignedApproverId.GetValueOrDefault();
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentException>(() => requisition.Approve(requisition.RequestedBy, null, now));
        Assert.Throws<ArgumentException>(() => requisition.Approve(Guid.NewGuid(), null, now));
        Assert.Throws<ArgumentException>(() => requisition.Reject(assigned, " ", now));
        Assert.Throws<ArgumentException>(() => requisition.ReturnForCorrection(assigned, null, now));
        Assert.Equal(RequisitionStatus.PendingApproval, requisition.Status);
    }

    private static Requisition Pending()
    {
        var now = DateTimeOffset.UtcNow;
        var result = new Requisition("REQ-202611-000001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            [new(Guid.NewGuid(), Guid.NewGuid(), 2.375m, null)], now);
        result.Submit(result.RequestedBy, Guid.NewGuid(), now);
        return result;
    }
}
