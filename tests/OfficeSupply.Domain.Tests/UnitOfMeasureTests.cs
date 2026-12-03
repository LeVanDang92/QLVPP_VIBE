using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Domain.Tests;

public sealed class UnitOfMeasureTests
{
    [Fact]
    public void Create_NormalizesCodeAndPreservesCreationMetadataDuringChanges()
    {
        var actor = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 11, 27, 8, 0, 0, TimeSpan.FromHours(7));
        var unit = new UnitOfMeasure("  piece  ", "  Cái  ", now, actor);
        var id = unit.Id;
        Assert.Equal(7, id.Version);
        Assert.Equal("PIECE", unit.Code);
        Assert.Equal("Cái", unit.Name);
        Assert.True(unit.IsActive);
        Assert.Equal(TimeSpan.Zero, unit.CreatedAt.Offset);

        var later = now.AddHours(1);
        unit.Update("  pack ", " Gói ", later, actor);
        Assert.Equal(("PACK", "Gói"), (unit.Code, unit.Name));
        Assert.Equal(later, unit.UpdatedAt);
        Assert.True(unit.Deactivate(later, actor));
        Assert.False(unit.Deactivate(later.AddHours(1), Guid.NewGuid()));
        Assert.False(unit.IsActive);
        Assert.Equal(later, unit.UpdatedAt);
        Assert.Equal(id, unit.Id);
        Assert.Equal(now, unit.CreatedAt);
        Assert.Equal(actor, unit.CreatedBy);
    }

    [Theory]
    [InlineData("", "Paper")]
    [InlineData("   ", "Paper")]
    [InlineData("PIECE", "   ")]
    [InlineData("PIECE", "")]
    public void Create_WithMissingRequiredField_RejectsIt(string code, string name) =>
        Assert.ThrowsAny<ArgumentException>(() => new UnitOfMeasure(code, name, DateTimeOffset.UtcNow, Guid.NewGuid()));

    [Theory]
    [InlineData(51, 5)]
    [InlineData(5, 201)]
    public void Create_WithOversizedField_RejectsIt(int codeSize, int nameSize) =>
        Assert.Throws<ArgumentException>(() =>
            new UnitOfMeasure(new string('A', codeSize), new string('A', nameSize), DateTimeOffset.UtcNow, Guid.NewGuid()));
}
