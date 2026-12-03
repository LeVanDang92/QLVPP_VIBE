using Microsoft.AspNetCore.Identity;

namespace OfficeSupply.Persistence.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public ApplicationUser()
    {
        Id = Guid.CreateVersion7();
    }

    public Guid? EmployeeId { get; set; }
    public bool IsActive { get; set; } = true;
    public long PermissionVersion { get; set; }
    public bool MustChangePassword { get; set; } = true;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}
