using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Domain.Inventory;

public sealed class Warehouse
{
    private Warehouse() { }

    public Warehouse(string code, string name, Guid? departmentId, DateTimeOffset now, Guid actor)
    {
        if (departmentId == Guid.Empty)
        {
            throw new ArgumentException("Department ID must be a valid identifier.", nameof(departmentId));
        }

        Id = Guid.CreateVersion7();
        Code = NormalizeCode(code);
        Name = NormalizeName(name);
        DepartmentId = departmentId;
        IsActive = true;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public Guid? DepartmentId { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public bool IsCentral => DepartmentId is null;

    public void Update(string code, string name, DateTimeOffset now, Guid actor)
    {
        var normalizedCode = NormalizeCode(code);
        var normalizedName = NormalizeName(name);
        Code = normalizedCode;
        Name = normalizedName;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }

    public bool Deactivate(DateTimeOffset now, Guid actor)
    {
        if (!IsActive)
        {
            return false;
        }

        IsActive = false;
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
        return true;
    }

    public static string NormalizeCode(string code) => OrganizationText.Code(code);
    public static string NormalizeName(string name) => OrganizationText.Required(name, 200, nameof(name));
}
