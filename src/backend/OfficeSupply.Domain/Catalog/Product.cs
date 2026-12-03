using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Domain.Catalog;

public sealed class Product
{
    private Product() { }

    public Product(ProductValues values, DateTimeOffset now, Guid actor)
    {
        Id = Guid.CreateVersion7();
        Apply(values);
        IsActive = true;
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public Guid CategoryId { get; private set; }
    public Guid UnitOfMeasureId { get; private set; }
    public string? Description { get; private set; }
    public decimal MinimumStockLevel { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public void Update(ProductValues values, DateTimeOffset now, Guid actor)
    {
        Apply(values);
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

    public static ProductValues Normalize(ProductValues values)
    {
        if (values.CategoryId == Guid.Empty || values.UnitOfMeasureId == Guid.Empty)
        {
            throw new ArgumentException("A category and a unit of measure are required.", nameof(values));
        }

        if (!MinimumStockQuantity.IsValid(values.MinimumStockLevel))
        {
            throw new ArgumentOutOfRangeException(nameof(values), "The minimum stock quantity is outside decimal(18,3).");
        }

        return values with
        {
            Code = OrganizationText.Code(values.Code),
            Name = OrganizationText.Required(values.Name, 200, nameof(values.Name)),
            Description = string.IsNullOrWhiteSpace(values.Description)
                ? null : OrganizationText.Required(values.Description, 1000, nameof(values.Description))
        };
    }

    private void Apply(ProductValues value)
    {
        var normalized = Normalize(value);
        Code = normalized.Code;
        Name = normalized.Name;
        CategoryId = normalized.CategoryId;
        UnitOfMeasureId = normalized.UnitOfMeasureId;
        Description = normalized.Description;
        MinimumStockLevel = normalized.MinimumStockLevel;
    }
}
