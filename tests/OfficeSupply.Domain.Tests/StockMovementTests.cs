using System.Globalization;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Domain.Tests;

public sealed class StockMovementTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.FromHours(7));
    private readonly Guid _warehouse = Guid.NewGuid();
    private readonly Guid _product = Guid.NewGuid();
    private readonly Guid _document = Guid.NewGuid();
    private readonly Guid _line = Guid.NewGuid();

    [Theory]
    [InlineData(StockMovementType.Receipt, StockMovementSourceType.GoodsReceipt, StockMovementLeg.Single, "999999999999999.999")]
    [InlineData(StockMovementType.TransferOut, StockMovementSourceType.StockTransfer, StockMovementLeg.Source, "-1.001")]
    [InlineData(StockMovementType.TransferIn, StockMovementSourceType.StockTransfer, StockMovementLeg.Destination, "1.001")]
    [InlineData(StockMovementType.Issue, StockMovementSourceType.StockIssue, StockMovementLeg.Single, "-999999999999999.999")]
    [InlineData(StockMovementType.StocktakeAdjustment, StockMovementSourceType.Stocktake, StockMovementLeg.Single, "-0.001")]
    [InlineData(StockMovementType.StocktakeAdjustment, StockMovementSourceType.Stocktake, StockMovementLeg.Single, "0.001")]
    public void Create_ValidMovement_PreservesSignedQuantityAndCreatesUtcAudit(StockMovementType type,
        StockMovementSourceType source, StockMovementLeg leg, string quantity)
    {
        var actor = Guid.NewGuid();
        var movement = new StockMovement(_warehouse, _product, type, Parse(quantity), Now, source,
            _document, _line, leg, null, Now.AddSeconds(1), actor);

        Assert.Equal(7, movement.Id.Version);
        Assert.Equal(_warehouse, movement.WarehouseId);
        Assert.Equal(_product, movement.ProductId);
        Assert.Equal(type, movement.MovementType);
        Assert.Equal(source, movement.SourceType);
        Assert.Equal(_document, movement.SourceId);
        Assert.Equal(_line, movement.SourceItemId);
        Assert.Equal(leg, movement.Leg);
        Assert.Equal(Parse(quantity), movement.QuantityDelta);
        Assert.Equal(TimeSpan.Zero, movement.OccurredAt.Offset);
        Assert.Equal(TimeSpan.Zero, movement.CreatedAt.Offset);
        Assert.Equal(Now.AddSeconds(1), movement.CreatedAt);
        Assert.Equal(actor, movement.CreatedBy);
        Assert.Null(movement.ReversesMovementId);
    }

    [Theory]
    [InlineData(StockMovementSourceType.GoodsReceipt, StockMovementLeg.ReverseSingle, "-1.125")]
    [InlineData(StockMovementSourceType.StockTransfer, StockMovementLeg.ReverseSource, "1.125")]
    [InlineData(StockMovementSourceType.StockTransfer, StockMovementLeg.ReverseDestination, "-1.125")]
    public void Create_ReversalShape_PreservesOriginalReference(StockMovementSourceType source, StockMovementLeg leg, string quantity)
    {
        var original = Guid.NewGuid();
        var movement = new StockMovement(_warehouse, _product, StockMovementType.Reversal, Parse(quantity), Now,
            source, _document, _line, leg, original, Now, null);

        Assert.Equal(original, movement.ReversesMovementId);
        Assert.Equal(Parse(quantity), movement.QuantityDelta);
    }

    [Theory]
    [InlineData(StockMovementType.Receipt, "0")]
    [InlineData(StockMovementType.Receipt, "-1")]
    [InlineData(StockMovementType.TransferIn, "-1")]
    [InlineData(StockMovementType.TransferOut, "1")]
    [InlineData(StockMovementType.Issue, "1")]
    [InlineData(StockMovementType.Receipt, "1000000000000000.000")]
    [InlineData(StockMovementType.Issue, "-1000000000000000.000")]
    [InlineData(StockMovementType.Receipt, "0.0001")]
    [InlineData(StockMovementType.Issue, "-0.5000")]
    public void Create_InvalidQuantity_RejectsInsteadOfRounding(StockMovementType type, string quantity) =>
        Assert.Throws<ArgumentOutOfRangeException>("quantityDelta", () =>
            new StockMovement(_warehouse, _product, type, Parse(quantity), Now, StockMovementSourceType.GoodsReceipt,
                _document, _line, StockMovementLeg.Single, null, Now, null));

    [Theory]
    [InlineData(StockMovementType.Receipt, StockMovementSourceType.StockIssue, StockMovementLeg.Single, false)]
    [InlineData(StockMovementType.TransferIn, StockMovementSourceType.StockTransfer, StockMovementLeg.Source, false)]
    [InlineData(StockMovementType.Receipt, StockMovementSourceType.GoodsReceipt, StockMovementLeg.Single, true)]
    [InlineData(StockMovementType.Reversal, StockMovementSourceType.GoodsReceipt, StockMovementLeg.ReverseSingle, false)]
    [InlineData(StockMovementType.Reversal, StockMovementSourceType.StockTransfer, StockMovementLeg.ReverseSingle, true)]
    [InlineData((StockMovementType)99, StockMovementSourceType.GoodsReceipt, StockMovementLeg.Single, false)]
    public void Create_InvalidSourceShape_Rejects(StockMovementType type, StockMovementSourceType source,
        StockMovementLeg leg, bool reverses) =>
        Assert.Throws<ArgumentException>("leg", () => new StockMovement(_warehouse, _product, type, 1m, Now,
            source, _document, _line, leg, reverses ? Guid.NewGuid() : null, Now, null));

    [Fact]
    public void Create_EmptySourceIdentifiers_Rejects()
    {
        Assert.Throws<ArgumentOutOfRangeException>("sourceId", () => new StockMovement(_warehouse, _product,
            StockMovementType.Receipt, 1m, Now, StockMovementSourceType.GoodsReceipt, Guid.Empty, _line,
            StockMovementLeg.Single, null, Now, null));
        Assert.Throws<ArgumentOutOfRangeException>("sourceItemId", () => new StockMovement(_warehouse, _product,
            StockMovementType.Receipt, 1m, Now, StockMovementSourceType.GoodsReceipt, _document, Guid.Empty,
            StockMovementLeg.Single, null, Now, null));
        Assert.Throws<ArgumentOutOfRangeException>("reversesMovementId", () => new StockMovement(_warehouse, _product,
            StockMovementType.Reversal, -1m, Now, StockMovementSourceType.GoodsReceipt, _document, _line,
            StockMovementLeg.ReverseSingle, Guid.Empty, Now, null));
    }

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
