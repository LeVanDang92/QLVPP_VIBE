using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Tests;

public sealed class RequisitionQuantityTests
{
    [Theory]
    [InlineData("1")]
    [InlineData("0.001")]
    [InlineData("999999999999999.999")]
    public void TryParse_CanonicalPositiveDecimal_Accepts(string input) => Assert.True(RequisitionQuantity.TryParse(input, out _));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.0001")]
    [InlineData("1000000000000000.000")]
    [InlineData("1e3")]
    [InlineData("1,25")]
    [InlineData("2.")]
    [InlineData(" 1 ")]
    public void TryParse_InvalidOrOutOfRangeDecimal_Rejects(string input) => Assert.False(RequisitionQuantity.TryParse(input, out _));
}
