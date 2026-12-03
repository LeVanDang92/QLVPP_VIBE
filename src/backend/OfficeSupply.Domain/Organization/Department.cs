namespace OfficeSupply.Domain.Organization;

public sealed class Department
{
    private Department()
    {
    }

    public Department(string code, string name, DateTimeOffset createdAt, Guid? createdBy)
    {
        Id = Guid.CreateVersion7();
        Code = NormalizeCode(code);
        Name = OrganizationText.Required(name, 200, nameof(name));
        IsActive = true;
        CreatedAt = createdAt.ToUniversalTime();
        CreatedBy = createdBy;
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public static string NormalizeCode(string code)
    {
        return OrganizationText.Code(code);
    }

    public void Edit(string code, string name, DateTimeOffset updatedAt, Guid? updatedBy)
    {
        var normalizedCode = NormalizeCode(code);
        var normalizedName = OrganizationText.Required(name, 200, nameof(name));

        Code = normalizedCode;
        Name = normalizedName;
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

    public void RecordManagerAssignmentChange(DateTimeOffset updatedAt, Guid updatedBy)
    {
        UpdatedAt = updatedAt.ToUniversalTime();
        UpdatedBy = updatedBy;
    }
}
