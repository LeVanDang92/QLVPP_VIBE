using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Domain.Tests;

public sealed class SupplierProductPriceTests
{
    [Fact]
    public void CloseAt_ShortensThePeriodAndPreservesValueAndProvenance()
    {
        var start = new DateOnly(2030, 1, 1);
        var actor = Guid.NewGuid();
        var quote = Guid.NewGuid();
        var price = new SupplierProductPrice(Guid.NewGuid(), Guid.NewGuid(), quote, 123.0125m, "VND", start,
            DateTimeOffset.UtcNow, actor);
        var id = price.Id;
        Assert.Throws<ArgumentOutOfRangeException>(() => price.CloseAt(start, DateTimeOffset.UtcNow, actor));
        price.CloseAt(start.AddDays(2), DateTimeOffset.UtcNow, actor);
        Assert.Throws<ArgumentOutOfRangeException>(() => price.CloseAt(start.AddDays(3), DateTimeOffset.UtcNow, actor));
        Assert.Equal((id, quote, 123.0125m, start, start.AddDays(2)),
            (price.Id, price.QuotationItemId, price.UnitPrice, price.EffectiveFrom, price.EffectiveTo));
    }
}
