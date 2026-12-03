using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Domain.Tests;

public sealed class WarehouseTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateUpdateAndDeactivate_PreserveClassificationAndIdentity(bool central)
    {
        Guid? department = central ? null : Guid.NewGuid();
        var actor = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 11, 27, 20, 0, 0, TimeSpan.FromHours(7));
        var warehouse = new Warehouse(" wh-01 ", " Kho thử ", department, now, actor);
        var id = warehouse.Id;
        Assert.Equal(7, id.Version);
        Assert.Equal("WH-01", warehouse.Code);
        Assert.Equal("Kho thử", warehouse.Name);
        Assert.Equal(central, warehouse.IsCentral);
        Assert.Equal(department, warehouse.DepartmentId);
        Assert.True(warehouse.IsActive);
        Assert.Equal(TimeSpan.Zero, warehouse.CreatedAt.Offset);

        warehouse.Update(" wh-02 ", " Kho mới ", now.AddHours(1), actor);
        Assert.Equal("WH-02", warehouse.Code);
        Assert.Equal("Kho mới", warehouse.Name);
        Assert.True(warehouse.Deactivate(now.AddHours(2), actor));
        Assert.False(warehouse.Deactivate(now.AddHours(3), actor));
        Assert.Equal(now.AddHours(2), warehouse.UpdatedAt);
        Assert.Equal(department, warehouse.DepartmentId);
        Assert.Equal(id, warehouse.Id);
        Assert.Equal(now, warehouse.CreatedAt);
        Assert.Equal(actor, warehouse.CreatedBy);
    }

    [Fact]
    public void Create_InvalidCodeNameOrDepartment_RejectsValues()
    {
        Assert.ThrowsAny<ArgumentException>(() => new Warehouse(" ", "Name", null, DateTimeOffset.UtcNow, Guid.NewGuid()));
        Assert.ThrowsAny<ArgumentException>(() => new Warehouse("WH", " ", null, DateTimeOffset.UtcNow, Guid.NewGuid()));
        Assert.ThrowsAny<ArgumentException>(() => new Warehouse(new string('X', 51), "Name", null, DateTimeOffset.UtcNow, Guid.NewGuid()));
        Assert.ThrowsAny<ArgumentException>(() => new Warehouse("WH", new string('X', 201), null, DateTimeOffset.UtcNow, Guid.NewGuid()));
        Assert.ThrowsAny<ArgumentException>(() => new Warehouse("WH", "Name", Guid.Empty, DateTimeOffset.UtcNow, Guid.NewGuid()));
    }
}
