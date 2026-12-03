using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Domain.Tests;

public sealed class OrganizationTests
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(7));

    [Fact]
    public void Create_ValidOrganizationData_NormalizesCodesAndRecordsUtcAudit()
    {
        var actor = Guid.CreateVersion7();
        var department = new Department(" it ", " Information Technology ", CreatedAt, actor);
        var employee = new Employee(" emp-01 ", " Example Employee ", " Person@example.test ", department,
            CreatedAt, actor);

        Assert.Equal(7, department.Id.Version);
        Assert.Equal(7, employee.Id.Version);
        Assert.Equal("IT", department.Code);
        Assert.Equal("Information Technology", department.Name);
        Assert.Equal("EMP-01", employee.Code);
        Assert.Equal("Example Employee", employee.Name);
        Assert.Equal("Person@example.test", employee.Email);
        Assert.Equal(department.Id, employee.DepartmentId);
        Assert.Equal(TimeSpan.Zero, department.CreatedAt.Offset);
        Assert.Equal(TimeSpan.Zero, employee.CreatedAt.Offset);
        Assert.Equal(CreatedAt, department.CreatedAt);
        Assert.Equal(actor, employee.CreatedBy);
        Assert.True(department.IsActive);
        Assert.True(employee.IsActive);
    }

    [Fact]
    public void Edit_InvalidDepartment_DoesNotChangeEmployee()
    {
        var currentDepartment = new Department("IT", "Information Technology", CreatedAt, null);
        var inactiveDepartment = new Department("HR", "Human Resources", CreatedAt, null);
        inactiveDepartment.Deactivate(CreatedAt.AddHours(1), null);
        var employee = new Employee("EMP-01", "Example Employee", "person@example.test", currentDepartment,
            CreatedAt, null);

        var exception = Assert.Throws<ArgumentException>(() => employee.Edit("EMP-02", "New Name",
            "new@example.test", inactiveDepartment, CreatedAt.AddHours(2), null));

        Assert.Equal("department", exception.ParamName);
        Assert.Equal("EMP-01", employee.Code);
        Assert.Equal(currentDepartment.Id, employee.DepartmentId);
        Assert.Null(employee.UpdatedAt);
    }

    [Fact]
    public void Create_InvalidText_RejectsInvalidBoundsAndEmail()
    {
        var department = new Department("IT", "Information Technology", CreatedAt, null);

        Assert.Throws<ArgumentException>(() => new Department("  ", "Name", CreatedAt, null));
        Assert.Throws<ArgumentException>(() => new Department(new string('a', 51), "Name", CreatedAt, null));
        Assert.Throws<ArgumentException>(() => new Department("IT2", new string('a', 201), CreatedAt, null));
        Assert.Throws<ArgumentException>(() => new Employee("EMP-01", "Example Employee", "Person <p@example.test>",
            department, CreatedAt, null));
    }

    [Fact]
    public void Deactivate_RepeatedAction_PreservesOriginalAudit()
    {
        var department = new Department("IT", "Information Technology", CreatedAt, null);
        var employee = new Employee("EMP-01", "Example Employee", "person@example.test", department,
            CreatedAt, null);
        var actor = Guid.CreateVersion7();
        var deactivatedAt = CreatedAt.AddHours(1);

        department.Deactivate(deactivatedAt, actor);
        employee.Deactivate(deactivatedAt, actor);
        department.Deactivate(deactivatedAt.AddHours(1), Guid.CreateVersion7());
        employee.Deactivate(deactivatedAt.AddHours(1), Guid.CreateVersion7());

        Assert.False(department.IsActive);
        Assert.False(employee.IsActive);
        Assert.Equal(deactivatedAt, department.UpdatedAt);
        Assert.Equal(deactivatedAt, employee.UpdatedAt);
        Assert.Equal(actor, department.UpdatedBy);
        Assert.Equal(actor, employee.UpdatedBy);
    }

    [Fact]
    public void AssignManager_CompositeIdentity_RequiresBothKeys()
    {
        var departmentId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();

        var manager = new DepartmentManager(departmentId, userId);

        Assert.Equal(departmentId, manager.DepartmentId);
        Assert.Equal(userId, manager.UserId);
        Assert.Throws<ArgumentException>(() => new DepartmentManager(Guid.Empty, userId));
        Assert.Throws<ArgumentException>(() => new DepartmentManager(departmentId, Guid.Empty));
    }
}
