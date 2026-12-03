using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Tests;

public sealed class DemandCoverageTests
{
    [Fact]
    public void Coverage_ReceiptAndFulfillmentConversions_KeepShortageExact()
    {
        var baseline = new DemandCoverage(2.125m, 3.250m, 4.125m);
        var received = baseline with { Reserved = 5.375m, OpenPurchase = 2m };
        var fulfilled = received with { Reserved = 4.250m, Fulfilled = 3.250m };

        foreach (var state in new[] { baseline, received, fulfilled })
        {
            Assert.True(state.TryGetShortage(10.125m, out var shortage));
            Assert.Equal(0.625m, shortage);
        }
        Assert.True(new DemandCoverage(0m, 999999999999999.998m, 0m)
            .TryGetShortage(999999999999999.999m, out var maximum));
        Assert.Equal(0.001m, maximum);
    }

    [Fact]
    public void Coverage_InvalidInputs_AreRejected()
    {
        Assert.False(new DemandCoverage(0m, 0m, 0m).TryGetShortage(0m, out _));
        Assert.False(new DemandCoverage(0m, 0m, 0m).TryGetShortage(10.0001m, out _));
        foreach (var state in new[]
        {
            new DemandCoverage(-1m, 2m, 3m), new DemandCoverage(2m, -1m, 3m), new DemandCoverage(2m, 3m, -1m),
            new DemandCoverage(3.125m, 4.125m, 3m), new DemandCoverage(0m, 0.0001m, 0m)
        })
            Assert.False(state.TryGetShortage(10m, out _));
    }
}
