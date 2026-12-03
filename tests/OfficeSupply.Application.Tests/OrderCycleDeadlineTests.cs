using OfficeSupply.Application.Features.OrderCycles;

namespace OfficeSupply.Application.Tests;

public sealed class OrderCycleDeadlineTests
{
    [Fact]
    public void VietnamBusinessTimeZone_ConvertsExampleDeadlineToUtc()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        var local = new DateTime(2026, 11, 30, 17, 0, 0, DateTimeKind.Unspecified);
        var expected = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expected, TimeZoneInfo.ConvertTimeToUtc(local, zone));
    }

    [Theory]
    [InlineData("2026-11-30T10:00:00Z", 0)]
    [InlineData("2026-11-30T10:00:00.1234567+00:00", 1234567)]
    public void TryParseUtc_ExplicitUtc_PreservesTicks(string value, long fraction)
    {
        Assert.True(OrderCycleDeadline.TryParseUtc(value, out var deadline));
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero).AddTicks(fraction), deadline);
        Assert.Equal(TimeSpan.Zero, deadline.Offset);
    }

    [Theory]
    [InlineData("2026-11-30")]
    [InlineData("2026-11-30T17:00:00")]
    [InlineData("2026-11-30T17:00:00+07:00")]
    [InlineData("2026-02-29T10:00:00Z")]
    [InlineData("2026-11-30T10:00:00.12345678Z")]
    public void TryParseUtc_NoncanonicalValue_Rejects(string value) =>
        Assert.False(OrderCycleDeadline.TryParseUtc(value, out _));
}
