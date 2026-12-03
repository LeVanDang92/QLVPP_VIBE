using System.Globalization;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Domain.Tests;

public sealed class StockBalanceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.FromHours(7));
    private readonly Guid _warehouseId = Guid.NewGuid();
    private readonly Guid _productId = Guid.NewGuid();

    [Fact]
    public void WithPhysicalMovement_ValidIssue_ReturnsNewBalanceAndPreservesReserved()
    {
        var actor = Guid.NewGuid();
        var original = new StockBalance(_warehouseId, _productId, 2.125m, 1.125m, Now, null);
        var issue = new StockMovement(_warehouseId, _productId, StockMovementType.Issue, -0.125m, Now,
            StockMovementSourceType.StockIssue, Guid.NewGuid(), Guid.NewGuid(), StockMovementLeg.Single,
            null, Now.AddMinutes(1), actor);

        var postedAt = Now.AddMinutes(2);
        var next = original.WithPhysicalMovement(issue, postedAt);

        Assert.Equal(2.125m, original.OnHand);
        Assert.Equal(2m, next.OnHand);
        Assert.Equal(original.Reserved, next.Reserved);
        Assert.Equal(0.875m, next.Available);
        Assert.Equal(original.CreatedAt, next.CreatedAt);
        Assert.Equal(postedAt.ToUniversalTime(), next.UpdatedAt);
        Assert.Equal(actor, next.UpdatedBy);
    }

    [Fact]
    public void WithPhysicalMovement_PositiveDeltaBeyondMaximum_RejectsWithoutRounding()
    {
        var balance = new StockBalance(_warehouseId, _productId, 999999999999999.999m, 0m, Now, null);
        var receipt = new StockMovement(_warehouseId, _productId, StockMovementType.Receipt, 0.001m, Now,
            StockMovementSourceType.GoodsReceipt, Guid.NewGuid(), Guid.NewGuid(), StockMovementLeg.Single,
            null, Now, null);

        Assert.Throws<ArgumentOutOfRangeException>("onHand", () => balance.WithPhysicalMovement(receipt, Now));
    }

    [Fact]
    public void CreateZero_ValidKey_UsesZeroAndUtcCreationAudit()
    {
        var actor = Guid.NewGuid();
        var balance = StockBalance.CreateZero(_warehouseId, _productId, Now, actor);

        Assert.Equal(_warehouseId, balance.WarehouseId);
        Assert.Equal(_productId, balance.ProductId);
        Assert.Equal(0m, balance.OnHand);
        Assert.Equal(0m, balance.Reserved);
        Assert.Equal(0m, balance.Available);
        Assert.Equal(TimeSpan.Zero, balance.CreatedAt.Offset);
        Assert.Equal(Now.ToUniversalTime(), balance.CreatedAt);
        Assert.Equal(actor, balance.CreatedBy);
        Assert.Null(balance.UpdatedAt);
        Assert.Null(balance.UpdatedBy);
    }

    [Fact]
    public void CreateZero_EmptyWarehouseOrProduct_RejectsKey()
    {
        Assert.Throws<ArgumentOutOfRangeException>("warehouseId",
            () => StockBalance.CreateZero(Guid.Empty, _productId, Now, null));
        Assert.Throws<ArgumentOutOfRangeException>("productId",
            () => StockBalance.CreateZero(_warehouseId, Guid.Empty, Now, null));
    }

    [Theory]
    [InlineData("1.100", "0.301", "0.799")]
    [InlineData("1.100", "1.100", "0.000")]
    [InlineData("999999999999999.999", "0.001", "999999999999999.998")]
    public void Materialize_ValidQuantities_DerivesExactAvailable(string onHand, string reserved, string available) =>
        Assert.Equal(Parse(available), new StockBalance(_warehouseId, _productId, Parse(onHand), Parse(reserved), Now, null).Available);

    [Theory]
    [InlineData("-0.001", "0", "onHand")]
    [InlineData("1", "-0.001", "reserved")]
    [InlineData("1", "1.001", "reserved")]
    [InlineData("1000000000000000.000", "0", "onHand")]
    [InlineData("1", "1000000000000000.000", "reserved")]
    [InlineData("0.0001", "0", "onHand")]
    [InlineData("1", "0.0001", "reserved")]
    [InlineData("1", "0.5000", "reserved")]
    public void Materialize_InvalidQuantities_RejectsWithoutRounding(string onHand, string reserved, string parameter) =>
        Assert.Throws<ArgumentOutOfRangeException>(parameter,
            () => new StockBalance(_warehouseId, _productId, Parse(onHand), Parse(reserved), Now, null));

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
