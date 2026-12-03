using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Domain.Catalog;

public sealed class UnitOfMeasure
{
    private UnitOfMeasure() { }

    public UnitOfMeasure(string code, string name, DateTimeOffset now, Guid actor)
    {
        Id = Guid.CreateVersion7();
        Code = OrganizationText.Code(code);
        Name = OrganizationText.Required(name, 200, nameof(name));
        IsActive = true;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public void Update(string code, string name, DateTimeOffset now, Guid actor)
    {
        var normalizedCode = OrganizationText.Code(code);
        var normalizedName = OrganizationText.Required(name, 200, nameof(name));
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
