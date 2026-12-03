using OfficeSupply.Application.Features.Products;

namespace OfficeSupply.Application.Tests;

public sealed class ProductReferenceTests
{
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    public void IsSelectable_RequiresActiveForAnyNewReference(bool active, bool unchanged, bool editing, bool expected)
    {
        var requested = Guid.NewGuid();
        Guid? current = editing ? unchanged ? requested : Guid.NewGuid() : null;
        Assert.Equal(expected, ProductReferences.IsSelectable(active, requested, current));
    }
}
