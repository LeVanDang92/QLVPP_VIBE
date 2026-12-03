using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Domain.Tests;

public sealed class PurchaseOrderTests
{
    private static readonly DateTimeOffset Now = new(2042, 2, 1, 7, 0, 0, TimeSpan.FromHours(7));
    private static readonly Guid Actor = Guid.NewGuid();

    [Fact]
    public void Draft_DefaultsToVndAndPreservesHeaderAndItemIdentityOnReplacement()
    {
        var line = new PurchaseOrderLine(Guid.NewGuid(), 1.125m, 93.6789m, Guid.NewGuid(), Guid.NewGuid());
        var draft = Draft([line]);
        var order = new PurchaseOrder("PO-204202-000001", draft, Now, Actor);
        var item = Assert.Single(order.Items);
        Assert.Equal(7, order.Id.Version);
        Assert.Equal(7, item.Id.Version);
        Assert.Equal(PurchaseOrderStatus.Draft, order.Status);
        Assert.Equal("VND", order.Currency);
        Assert.Equal("Initial draft", order.Notes);
        Assert.Equal(draft.ExpectedDate, order.ExpectedDate);
        Assert.Null(order.OrderedAt);
        Assert.Equal(TimeSpan.Zero, order.CreatedAt.Offset);
        Assert.Equal(Actor, item.CreatedBy);
        Assert.Equal(order.Id, item.PurchaseOrderId);

        var change = order.ReplaceDraftItems([line with { Quantity = 2.345m }], Now, Actor);
        Assert.True(change.Changed);
        Assert.Empty(change.Removed);
        Assert.Same(item, Assert.Single(order.Items));
        Assert.Equal((2.345m, line.UnitPrice, line.QuotationItemId, line.PriceId),
            (item.Quantity, item.UnitPrice, item.QuotationItemId, item.PriceId));
        Assert.False(order.ReplaceDraftItems([line with { Quantity = 2.345m }], Now, Actor).Changed);
        Assert.Same(item, Assert.Single(order.ReplaceDraftItems([], Now, Actor).Removed));
        Assert.Empty(order.Items);
    }

    [Fact]
    public void Draft_RejectsDuplicateProductInvalidReferencesAndUnsupportedCurrencyBeforeMutation()
    {
        var line = new PurchaseOrderLine(Guid.NewGuid(), 1m, 1m);
        var draft = Draft([line]);
        var order = new PurchaseOrder("PO-204202-000001", draft, Now, Actor);
        Assert.Throws<ArgumentException>(() => new PurchaseOrder("DRAFT", draft with { Currency = "USD" }, Now, Actor));
        Assert.Throws<ArgumentException>(() => new PurchaseOrder("DRAFT", draft with { SupplierId = Guid.Empty }, Now, Actor));
        Assert.Throws<ArgumentException>(() => new PurchaseOrder("DRAFT", draft with { WarehouseId = Guid.Empty }, Now, Actor));
        Assert.Throws<ArgumentException>(() => order.ReplaceDraftItems([line, line with { Quantity = 2m }], Now, Actor));
        Assert.Throws<ArgumentException>(() => order.ReplaceDraftItems([line with { PriceId = Guid.Empty }], Now, Actor));
        Assert.Equal(line.Quantity, Assert.Single(order.Items).Quantity);
        Assert.Null(order.UpdatedAt);
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.Confirmed)]
    [InlineData(PurchaseOrderStatus.PartiallyReceived)]
    [InlineData(PurchaseOrderStatus.Received)]
    [InlineData(PurchaseOrderStatus.Closed)]
    [InlineData(PurchaseOrderStatus.Cancelled)]
    public void ReplaceDraftItems_RejectsEveryNonDraftStatus(PurchaseOrderStatus status)
    {
        var line = new PurchaseOrderLine(Guid.NewGuid(), 1m, 8m, Guid.NewGuid(), Guid.NewGuid());
        var order = new PurchaseOrder("PO-204202-000001", Draft([line]), Now, Actor);
        typeof(PurchaseOrder).GetProperty(nameof(PurchaseOrder.Status))?.SetValue(order, status);
        Assert.Equal(status, order.Status);
        Assert.Throws<InvalidOperationException>(() => order.ReplaceDraftItems([line with { UnitPrice = 10m }], Now, Actor));
        Assert.Equal(line.UnitPrice, Assert.Single(order.Items).UnitPrice);
    }

    [Fact]
    public void Amounts_RoundEachLineAwayFromZeroBeforeSumming()
    {
        var line = new PurchaseOrderLine(Guid.NewGuid(), 1.500m, 1.0000m);
        Assert.Equal(2m, PurchaseOrderMoney.LineAmount(line.Quantity, line.UnitPrice));
        Assert.Equal(4m, PurchaseOrderMoney.Total([line, line with { ProductId = Guid.NewGuid() }]));
        Assert.Equal(0m, PurchaseOrderMoney.LineAmount(1m, 0.4999m));
        Assert.Equal(1m, PurchaseOrderMoney.LineAmount(1m, 0.5000m));
        Assert.Equal(999999999999999m, PurchaseOrderMoney.LineAmount(1m, 999999999999999.4999m));
    }

    [Fact]
    public void Item_KeepsTheSelectedAmountAndPriceIdWhenTheSourcePeriodCloses()
    {
        var product = Guid.NewGuid();
        var draft = Draft([]);
        var start = new DateOnly(2042, 2, 1);
        var price = new SupplierProductPrice(draft.SupplierId, product, null, 15.1234m, "VND", start, Now, Actor);
        var line = new PurchaseOrderLine(product, 1m, price.UnitPrice, PriceId: price.Id);
        var order = new PurchaseOrder("PO-204202-000001", draft with { Items = [line] }, Now, Actor);
        price.CloseAt(start.AddDays(1), Now, Actor);
        var newPrice = new SupplierProductPrice(draft.SupplierId, product, null, 98.7654m, "VND", start.AddDays(1), Now, Actor);
        var snapshot = Assert.Single(order.Items);
        Assert.Equal(price.Id, snapshot.PriceId);
        Assert.NotEqual(newPrice.Id, snapshot.PriceId);
        Assert.Equal(15.1234m, snapshot.UnitPrice);
    }

    [Fact]
    public void Amounts_RejectScaleInputRangeAndLineOrDocumentOverflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderMoney.LineAmount(0m, 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderMoney.LineAmount(-1m, 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderMoney.LineAmount(1.0001m, 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderMoney.LineAmount(1000000000000000m, 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderMoney.LineAmount(1m, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderMoney.LineAmount(1m, -1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderMoney.LineAmount(1m, 0.99999m));
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseOrderMoney.LineAmount(1m, 1000000000000000m));
        Assert.Throws<OverflowException>(() => PurchaseOrderMoney.LineAmount(999999999999999.999m, 999999999999999.9999m));
        Assert.Throws<OverflowException>(() => PurchaseOrderMoney.LineAmount(1000000m, 1000000000m));
        Assert.Throws<OverflowException>(() => PurchaseOrderMoney.LineAmount(1m, 999999999999999.5000m));

        var line = new PurchaseOrderLine(Guid.NewGuid(), 1m, 500000000000000m);
        Assert.Throws<OverflowException>(() => PurchaseOrderMoney.Total([line, line with { ProductId = Guid.NewGuid() }]));
    }

    private static PurchaseOrderDraft Draft(IReadOnlyList<PurchaseOrderLine> lines) =>
        new(Guid.NewGuid(), Guid.NewGuid(), null, new DateOnly(2042, 2, 12), "  Initial draft  ", lines);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancel_ReleasesOnlyPreviouslyConfirmedAllocationsAndPreservesSnapshots(bool confirmed)
    {
        var line = new PurchaseOrderLine(Guid.NewGuid(), 1.003m, 3.1459m, Guid.NewGuid());
        var order = new PurchaseOrder("PO-204202-000001", Draft([line]), Now, Actor);
        var item = Assert.Single(order.Items);
        var demand = Guid.NewGuid();
        order.ReplaceDraftAllocations(new Dictionary<Guid, IReadOnlyList<PurchaseAllocationLine>>
        {
            [line.ProductId] = [new(demand, 1.003m)]
        }, Now, Actor);
        var allocation = Assert.Single(item.Allocations);
        if (confirmed) order.Confirm(Now, Actor);

        order.Cancel(Now.AddHours(1), Actor);

        Assert.Equal(PurchaseOrderStatus.Cancelled, order.Status);
        Assert.Equal(confirmed ? Now : (DateTimeOffset?)null, order.OrderedAt);
        Assert.Equal((1.003m, 0m, confirmed ? 1.003m : 0m),
            (allocation.Quantity, allocation.ReceivedQuantity, allocation.CancelledQuantity));
        Assert.Same(allocation, Assert.Single(Assert.Single(order.Items).Allocations));
        Assert.Equal((line.UnitPrice, line.QuotationItemId), (item.UnitPrice, item.QuotationItemId));
        Assert.Throws<InvalidOperationException>(() => order.Cancel(Now, Actor));
    }

    [Fact]
    public void Allocations_RequireFullCoverageAndPreserveIdsForAnExistingDemand()
    {
        var product = Guid.NewGuid();
        var demand = Guid.NewGuid();
        var another = Guid.NewGuid();
        var order = new PurchaseOrder("PO-204202-000001", Draft([new(product, 1.5m, 2m)]), Now, Actor);
        var item = Assert.Single(order.Items);
        var proposal = new Dictionary<Guid, IReadOnlyList<PurchaseAllocationLine>> { [product] = [new(demand, 1m), new(another, 0.5m)] };
        Assert.Empty(order.ReplaceDraftAllocations(proposal, Now, Actor));
        var original = Assert.Single(item.Allocations, row => row.RequisitionItemId == demand);
        Assert.Equal(7, original.Id.Version);
        Assert.Equal((0m, 0m), (original.ReceivedQuantity, original.CancelledQuantity));

        proposal[product] = [new(demand, 1m)];
        Assert.Throws<InvalidOperationException>(() => order.ReplaceDraftAllocations(proposal, Now, Actor));
        Assert.Equal(2, item.Allocations.Count);
        proposal[product] = [new(demand, 1.5m)];
        Assert.Equal(another, Assert.Single(order.ReplaceDraftAllocations(proposal, Now, Actor)).RequisitionItemId);
        Assert.Same(original, Assert.Single(item.Allocations));
        Assert.Equal(1.5m, original.Quantity);
    }
}
