using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Domain.Tests;

public sealed class SupplierTests
{
    private readonly Guid actor = Guid.NewGuid();
    private readonly DateTimeOffset now = new(2026, 11, 27, 19, 0, 0, TimeSpan.FromHours(7));

    [Fact]
    public void Create_WithContacts_TrimsAndPreservesPhoneAndVietnameseText()
    {
        var values = new SupplierValues(" sup-01 ", " Công ty Văn phòng phẩm ", " sales@example.test ",
            " 024 1234 5678 ", " Hà Nội, Việt Nam ");
        var supplier = new Supplier(values, now, actor);
        Assert.Equal(7, supplier.Id.Version);
        Assert.Equal("SUP-01", supplier.Code);
        Assert.Equal("Công ty Văn phòng phẩm", supplier.Name);
        Assert.Equal("sales@example.test", supplier.Email);
        Assert.Equal("024 1234 5678", supplier.Phone);
        Assert.Equal("Hà Nội, Việt Nam", supplier.Address);
        Assert.Equal(TimeSpan.Zero, supplier.CreatedAt.Offset);
        Assert.True(supplier.IsActive);
    }

    [Fact]
    public void UpdateAndDeactivate_WithOptionalFields_PreserveIdentityAndCreationAudit()
    {
        var values = new SupplierValues("SUP", "Supplier", null, null, null);
        var supplier = new Supplier(values, now, actor);
        var id = supplier.Id;
        Assert.Null(supplier.Email);
        Assert.Null(supplier.Phone);
        Assert.Null(supplier.Address);

        supplier.Update(values with
        {
            Code = "sup-new",
            Name = "Tên mới",
            Email = "ops@example.test",
            Phone = " +82 2 0123 4567 ",
            Address = "Seoul"
        }, now.AddHours(1), actor);
        Assert.Equal("SUP-NEW", supplier.Code);
        Assert.Equal("Tên mới", supplier.Name);
        Assert.Equal("+82 2 0123 4567", supplier.Phone);
        supplier.Update(values with { Email = " ", Phone = "", Address = "  " }, now.AddHours(2), actor);
        Assert.Null(supplier.Email);
        Assert.Null(supplier.Phone);
        Assert.Null(supplier.Address);
        Assert.True(supplier.Deactivate(now.AddHours(3), actor));
        Assert.False(supplier.Deactivate(now.AddHours(4), actor));
        Assert.False(supplier.IsActive);
        Assert.Equal(now.AddHours(3), supplier.UpdatedAt);
        Assert.Equal(now, supplier.CreatedAt);
        Assert.Equal(actor, supplier.CreatedBy);
        Assert.Equal(id, supplier.Id);
    }

    [Fact]
    public void Create_WithInvalidRequiredFieldsOrContacts_RejectsInput()
    {
        var valid = new SupplierValues("SUP", "Supplier", null, null, null);
        var invalid = new[]
        {
            valid with { Code = " " }, valid with { Name = "" }, valid with { Code = new string('A', 51) },
            valid with { Name = new string('A', 201) }, valid with { Email = "invalid-email" },
            valid with { Email = "Display <a@example.test>" }, valid with { Email = new string('a', 257) },
            valid with { Phone = new string('0', 33) }, valid with { Address = new string('A', 1001) }
        };
        Assert.All(invalid, values => Assert.ThrowsAny<ArgumentException>(() => new Supplier(values, now, actor)));
    }
}
