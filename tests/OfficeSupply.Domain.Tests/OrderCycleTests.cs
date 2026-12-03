using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Tests;

public sealed class OrderCycleTests
{
    [Fact]
    public void Lifecycle_ExpiredOpen_CanExtendAndRetainsMostRecentReopeningReason()
    {
        var now = new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);
        var actor = Guid.NewGuid();
        var cycle = new OrderCycle("2026-10", now.AddDays(-1), now, actor);
        Assert.Throws<ArgumentOutOfRangeException>(() => cycle.Open(now, actor));
        cycle.UpdateDraft("2026-09", now.AddTicks(1), now, actor);
        cycle.Open(now, actor);
        Assert.Throws<InvalidOperationException>(() => cycle.UpdateDraft("2026-12", now, now, actor));
        Assert.False(cycle.IsSubmissionWindowOpen(now.AddTicks(1)));
        cycle.ExtendDeadline(now.AddDays(1), "Renew", now.AddDays(0.5), actor);
        Assert.Equal(OrderCycleStatus.Open, cycle.Status);
        cycle.Close(now.AddDays(0.5), actor);
        Assert.Throws<ArgumentException>(() => cycle.Reopen(now.AddDays(2), " ", now.AddDays(0.5), actor));
        cycle.Reopen(now.AddDays(2), " Reopen ", now.AddDays(0.5), actor);
        cycle.ExtendDeadline(now.AddDays(3), "Different reason", now.AddDays(1), actor);
        Assert.Equal("Reopen", cycle.ReopenedReason);
        Assert.Equal("2026-09", cycle.Code);
    }
    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("0000-01")]
    [InlineData("2026-1")]
    [InlineData(" 2026-01")]
    public void IsValidCode_InvalidCalendarMonth_RejectsIt(string code) => Assert.False(OrderCycle.IsValidCode(code));

    [Fact]
    public void Constructor_ValidCycle_NormalizesDeadlineToUtcAndStartsDraft()
    {
        var local = new DateTimeOffset(2026, 11, 30, 17, 0, 0, TimeSpan.FromHours(7)).AddTicks(1);
        var actor = Guid.NewGuid();
        var cycle = new OrderCycle("2026-11", local, local.AddDays(-1), actor);
        Assert.Equal(OrderCycleStatus.Draft, cycle.Status);
        Assert.Equal(actor, cycle.CreatedBy);
        Assert.Equal("2026-11", cycle.Code);
        Assert.Equal(TimeSpan.Zero, cycle.DeadlineAt.Offset);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero).AddTicks(1), cycle.DeadlineAt);
        Assert.False(cycle.IsSubmissionWindowOpen(local.AddTicks(-1)));
        Assert.Throws<InvalidOperationException>(() => cycle.Close(local, actor));
    }
}
