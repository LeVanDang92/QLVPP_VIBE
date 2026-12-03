using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Tests;

public sealed class WarehouseAssignmentSetTests
{
    [Fact]
    public void Canonicalize_RejectsMalformedSetsAndPreservesEmptySets()
    {
        var warehouse = Guid.NewGuid();
        Assert.Null(WarehouseAssignmentSet.Canonicalize(null));
        Assert.Null(WarehouseAssignmentSet.Canonicalize([Guid.Empty]));
        Assert.Null(WarehouseAssignmentSet.Canonicalize([warehouse, warehouse]));
        Assert.Empty(Assert.IsType<Guid[]>(WarehouseAssignmentSet.Canonicalize([])));
    }

    [Fact]
    public void Canonicalize_UsesIdenticalOrderForEquivalentSets()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Assert.Equal(WarehouseAssignmentSet.Canonicalize([first, second]), WarehouseAssignmentSet.Canonicalize([second, first]));
    }
}
