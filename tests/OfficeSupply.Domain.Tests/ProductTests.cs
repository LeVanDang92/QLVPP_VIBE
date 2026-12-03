using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Domain.Tests;

public sealed class ProductTests
{
    private readonly Guid actor = Guid.NewGuid();
    private readonly DateTimeOffset now = new(2026, 11, 27, 19, 0, 0, TimeSpan.FromHours(7));

    [Fact]
    public void UpdateAndDeactivate_PreserveIdentityAndCreationAudit()
    {
        var initial = Values() with { Code = " paper-a4 ", Name = " Giấy A4 ", Description = "   " };
        var product = new Product(initial, now, actor);
        var id = product.Id;
        Assert.Equal(7, id.Version);
        Assert.Equal("PAPER-A4", product.Code);
        Assert.Equal("Giấy A4", product.Name);
        Assert.Equal(TimeSpan.Zero, product.CreatedAt.Offset);
        Assert.Null(product.Description);
        Assert.Equal(0m, product.MinimumStockLevel);
        Assert.True(product.IsActive);

        var edited = Values() with { MinimumStockLevel = 1.125m, Description = " Một ram " };
        product.Update(edited, now.AddHours(1), actor);
        Assert.Equal(edited.CategoryId, product.CategoryId);
        Assert.Equal(edited.UnitOfMeasureId, product.UnitOfMeasureId);
        Assert.Equal("Một ram", product.Description);
        Assert.Equal(1.125m, product.MinimumStockLevel);
        Assert.True(product.Deactivate(now.AddHours(2), actor));
        Assert.False(product.Deactivate(now.AddHours(3), actor));
        Assert.False(product.IsActive);
        Assert.Equal(id, product.Id);
        Assert.Equal(actor, product.CreatedBy);
        Assert.Equal(now, product.CreatedAt);
        Assert.Equal(now.AddHours(2), product.UpdatedAt);
    }

    [Fact]
    public void Create_RejectsInvalidLengthMissingReferencesAndOutOfRangeValues()
    {
        var input = Values();
        var invalid = new[]
        {
            input with { Code = "  " }, input with { Name = "" }, input with { Code = new string('X', 51) },
            input with { Name = new string('X', 201) }, input with { Description = new string('X', 1001) },
            input with { CategoryId = Guid.Empty }, input with { UnitOfMeasureId = Guid.Empty },
            input with { MinimumStockLevel = -1m }, input with { MinimumStockLevel = 0.0001m },
            input with { MinimumStockLevel = 1000000000000000m }, input with { MinimumStockLevel = 1.0000m }
        };
        Assert.All(invalid, values => Assert.ThrowsAny<ArgumentException>(() => new Product(values, now, actor)));
    }

    private static ProductValues Values() => new("SKU", "Paper", Guid.NewGuid(), Guid.NewGuid(), null, 0m);
}
