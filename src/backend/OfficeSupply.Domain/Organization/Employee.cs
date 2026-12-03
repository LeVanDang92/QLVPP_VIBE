using System.Net.Mail;

namespace OfficeSupply.Domain.Organization;

public sealed class Employee
{
    private Employee()
    {
    }

    public Employee(string code, string name, string email, Department department, DateTimeOffset createdAt, Guid? createdBy)
    {
        Id = Guid.CreateVersion7();
        Code = NormalizeCode(code);
        Name = OrganizationText.Required(name, 200, nameof(name));
        Email = NormalizeEmail(email);
        DepartmentId = GetActiveDepartmentId(department);
        IsActive = true;
        CreatedAt = createdAt.ToUniversalTime();
        CreatedBy = createdBy;
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public Guid DepartmentId { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public static string NormalizeCode(string code)
    {
        return OrganizationText.Code(code);
    }

    public void Edit(string code, string name, string email, Department department, DateTimeOffset updatedAt, Guid? updatedBy)
    {
        var normalizedCode = NormalizeCode(code);
        var normalizedName = OrganizationText.Required(name, 200, nameof(name));
        var normalizedEmail = NormalizeEmail(email);
        var departmentId = GetActiveDepartmentId(department);

        Code = normalizedCode;
        Name = normalizedName;
        Email = normalizedEmail;
        DepartmentId = departmentId;
        UpdatedAt = updatedAt.ToUniversalTime();
        UpdatedBy = updatedBy;
    }

    public void Deactivate(DateTimeOffset updatedAt, Guid? updatedBy)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        UpdatedAt = updatedAt.ToUniversalTime();
        UpdatedBy = updatedBy;
    }

    private static string NormalizeEmail(string email)
    {
        var value = OrganizationText.Required(email, 256, nameof(email));
        if (!MailAddress.TryCreate(value, out var address) || address.Address != value)
        {
            throw new ArgumentException("A single email address is required.", nameof(email));
        }

        return value;
    }

    private static Guid GetActiveDepartmentId(Department department)
    {
        ArgumentNullException.ThrowIfNull(department);
        if (!department.IsActive)
        {
            throw new ArgumentException("The employee's department must be active.", nameof(department));
        }

        return department.Id;
    }
}
