using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Domain.Tests;

public sealed class MinimumStockQuantityTests
{
    [Theory]
    [InlineData("0", "0.000")]
    [InlineData("00025.2", "25.200")]
    [InlineData("12.345", "12.345")]
    [InlineData("999999999999999.999", "999999999999999.999")]
    public void Parse_ValidDecimalString_RetainsExactQuantity(string input, string expected)
    {
        Assert.True(MinimumStockQuantity.TryParse(input, out var value));
        Assert.Equal(expected, MinimumStockQuantity.Format(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-0.001")]
    [InlineData("1.0000")]
    [InlineData("1000000000000000.000")]
    [InlineData("1,250")]
    [InlineData("1e3")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData(".5")]
    [InlineData("1.")]
    [InlineData(" 1.25")]
    [InlineData("１２.３")]
    public void Parse_InvalidDecimalString_IsRejected(string? input) =>
        Assert.False(MinimumStockQuantity.TryParse(input, out _));
}
