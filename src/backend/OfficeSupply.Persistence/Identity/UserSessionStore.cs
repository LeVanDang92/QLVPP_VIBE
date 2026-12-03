using Microsoft.EntityFrameworkCore;

namespace OfficeSupply.Persistence.Identity;

public sealed class UserSessionStore(OfficeSupplyDbContext database, TimeProvider timeProvider)
{
    public static readonly TimeSpan IdleLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromHours(8);

    public async Task<Guid> CreateAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var session = new UserSession(user, timeProvider.GetUtcNow());
        database.UserSessions.Add(session);
        await database.SaveChangesAsync(cancellationToken);
        return session.Id;
    }

    public async Task<bool> ValidateAndTouchAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var oldestActivity = now - IdleLifetime;
        var oldestSession = now - AbsoluteLifetime;
        var updated = await database.UserSessions
            .Where(session => session.Id == sessionId && session.UserId == userId && session.RevokedAt == null &&
                session.CreatedAt > oldestSession && session.LastSeenAt > oldestActivity &&
                database.Users.Any(user => user.Id == userId && user.IsActive &&
                    user.SecurityStamp == session.SecurityStamp && user.PermissionVersion == session.PermissionVersion))
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.LastSeenAt,
                session => session.LastSeenAt > now ? session.LastSeenAt : now), cancellationToken);
        return updated == 1;
    }

    public Task RevokeAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return database.UserSessions.Where(session =>
            session.Id == sessionId && session.UserId == userId && session.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAt, now), cancellationToken);
    }
}
