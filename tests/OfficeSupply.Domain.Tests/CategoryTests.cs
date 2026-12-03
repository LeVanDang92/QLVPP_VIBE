using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Domain.Tests;

public sealed class CategoryTests
{
    [Fact]
    public void Create_NormalizesCodeAndPreservesCreationMetadataDuringChanges()
    {
        var actor = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.FromHours(7));
        var category = new Category("  paper  ", "  Giấy  ", now, actor);
        var id = category.Id;
        Assert.Equal(7, id.Version);
        Assert.Equal("PAPER", category.Code);
        Assert.Equal("Giấy", category.Name);
        Assert.True(category.IsActive);
        Assert.Equal(TimeSpan.Zero, category.CreatedAt.Offset);

        var later = now.AddHours(1);
        category.Update("  pens ", " Bút ", later, actor);
        Assert.Equal(("PENS", "Bút"), (category.Code, category.Name));
        Assert.Equal(later, category.UpdatedAt);
        Assert.True(category.Deactivate(later, actor));
        Assert.False(category.Deactivate(later.AddHours(1), Guid.NewGuid()));
        Assert.False(category.IsActive);
        Assert.Equal(later, category.UpdatedAt);
        Assert.Equal(id, category.Id);
        Assert.Equal(now, category.CreatedAt);
        Assert.Equal(actor, category.CreatedBy);
    }

    [Theory]
    [InlineData("", "Paper")]
    [InlineData("   ", "Paper")]
    [InlineData("PAPER", "   ")]
    [InlineData("PAPER", "")]
    public void Create_WithMissingRequiredField_RejectsIt(string code, string name) =>
        Assert.ThrowsAny<ArgumentException>(() => new Category(code, name, DateTimeOffset.UtcNow, Guid.NewGuid()));

    [Theory]
    [InlineData(51, 5)]
    [InlineData(5, 201)]
    public void Create_WithOversizedField_RejectsIt(int codeSize, int nameSize) =>
        Assert.Throws<ArgumentException>(() =>
            new Category(new string('A', codeSize), new string('A', nameSize), DateTimeOffset.UtcNow, Guid.NewGuid()));
}
