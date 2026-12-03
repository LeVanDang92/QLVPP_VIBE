namespace OfficeSupply.Persistence.Identity;

public sealed class UserSession
{
    private UserSession()
    {
    }

    public UserSession(ApplicationUser user, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        UserId = user.Id;
        SecurityStamp = user.SecurityStamp ?? throw new InvalidOperationException("The user has no security stamp.");
        PermissionVersion = user.PermissionVersion;
        CreatedAt = now;
        LastSeenAt = now;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string SecurityStamp { get; private set; } = string.Empty;
    public long PermissionVersion { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastSeenAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
}
