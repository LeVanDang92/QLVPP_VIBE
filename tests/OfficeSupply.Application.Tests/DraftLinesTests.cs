using OfficeSupply.Application.Features.Requisitions;

namespace OfficeSupply.Application.Tests;

public sealed class DraftLinesTests
{
    [Fact]
    public void Canonicalize_DuplicateProduct_MergesExactQuantityAndDistinctReasons()
    {
        var product = Guid.NewGuid();
        RequisitionLineInput?[] items = [new(product, "3.250", " Z "), new(product, "2.500", " A "), new(product, "0.001", "Z")];
        var line = Assert.Single(Assert.IsType<OfficeSupply.Domain.Procurement.RequisitionLine[]>(DraftLines.Canonicalize(items)));
        Assert.Equal(5.751m, line.Quantity);
        Assert.Equal("A\nZ", line.Reason);
        Assert.Equal(line, Assert.Single(DraftLines.Canonicalize(items.Reverse().ToArray()) ?? []));
    }

    [Fact]
    public void Canonicalize_InvalidOriginalOrOverflow_FailsBeforeWriting()
    {
        var product = Guid.NewGuid();
        Assert.Null(DraftLines.Canonicalize([]));
        Assert.Null(DraftLines.Canonicalize([new(product, "-1", null), new(product, "3", null)]));
        Assert.Null(DraftLines.Canonicalize([new(product, "999999999999999.999", null), new(product, "0.001", null)]));
        Assert.Null(DraftLines.Canonicalize([new(product, "1", new string('A', 600)), new(product, "1", new string('B', 600))]));
    }
}
