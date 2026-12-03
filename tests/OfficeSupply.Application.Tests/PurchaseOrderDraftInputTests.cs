using OfficeSupply.Application.Features.PurchaseOrders;

namespace OfficeSupply.Application.Tests;

public sealed class PurchaseOrderDraftInputTests
{
    [Fact]
    public void Normalize_SortsAllocationsAndRejectsDuplicateDemandForOneProduct()
    {
        var first = Guid.Parse("10000000-0000-0000-0000-000000000000");
        var second = Guid.Parse("20000000-0000-0000-0000-000000000000");
        var line = new PurchaseOrderDraftLine(Guid.NewGuid(), 2m, null, null, [new(second, 1m), new(first, 1m)]);
        var input = new PurchaseOrderDraftInput(Guid.NewGuid(), Guid.NewGuid(), " vnd ", null, "  note  ", [line]);
        var normalized = Assert.IsType<PurchaseOrderDraftInput>(input.Normalize());
        Assert.Equal("VND", normalized.Currency);
        Assert.Equal("note", normalized.Notes);
        Assert.Equal(first, normalized.Items[0].Allocations[0].RequisitionItemId);
        Assert.Null((input with { Items = [line with { Allocations = [new(first, 1m), new(first, 1m)] }] }).Normalize());
    }
}
