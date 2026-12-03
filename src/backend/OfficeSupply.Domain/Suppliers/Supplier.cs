using System.Net.Mail;
using OfficeSupply.Domain.Organization;

namespace OfficeSupply.Domain.Suppliers;

public sealed class Supplier
{
    private Supplier() { }

    public Supplier(SupplierValues values, DateTimeOffset now, Guid actor)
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
    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public string? Address { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public void Update(SupplierValues values, DateTimeOffset now, Guid actor)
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

    public static SupplierValues Normalize(SupplierValues values)
    {
        var email = Optional(values.Email, 256, nameof(values.Email));
        if (email is not null && (email.Contains('\r') || email.Contains('\n') ||
            !MailAddress.TryCreate(email, out var address) || !string.Equals(address.Address, email, StringComparison.Ordinal)))
        {
            throw new ArgumentException("A single email address is required.", nameof(values.Email));
        }

        return values with
        {
            Code = OrganizationText.Code(values.Code),
            Name = OrganizationText.Required(values.Name, 200, nameof(values.Name)),
            Email = email,
            Phone = Optional(values.Phone, 32, nameof(values.Phone)),
            Address = Optional(values.Address, 1000, nameof(values.Address))
        };
    }

    private static string? Optional(string? value, int length, string field) =>
        string.IsNullOrWhiteSpace(value) ? null : OrganizationText.Required(value, length, field);

    private void Apply(SupplierValues values)
    {
        var normalized = Normalize(values);
        Code = normalized.Code;
        Name = normalized.Name;
        Email = normalized.Email;
        Phone = normalized.Phone;
        Address = normalized.Address;
    }
}
