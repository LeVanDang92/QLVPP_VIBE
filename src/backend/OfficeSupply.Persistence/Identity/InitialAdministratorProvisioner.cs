using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace OfficeSupply.Persistence.Identity;

public sealed class InitialAdministratorProvisioner(
    OfficeSupplyDbContext db,
    UserManager<ApplicationUser> users,
    RoleManager<ApplicationRole> roles,
    TimeProvider timeProvider)
{
    public async Task<IdentityResult> CreateAsync(
        string userName, string email, string password, CancellationToken cancellationToken = default)
    {
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        await AdministrationWriter.LockAsync(db, cancellationToken);
        var adminRole = await roles.FindByNameAsync("SystemAdmin");
        if (adminRole is null)
        {
            return IdentityResult.Failed(new IdentityError { Code = "AdministratorRoleMissing" });
        }

        if (await db.UserRoles.AnyAsync(link => link.RoleId == adminRole.Id, cancellationToken))
        {
            return IdentityResult.Failed(new IdentityError { Code = "AdministratorAlreadyProvisioned" });
        }

        var user = new ApplicationUser
        {
            UserName = userName,
            Email = email,
            CreatedAt = timeProvider.GetUtcNow()
        };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            return created;
        }

        var assigned = await users.AddToRoleAsync(user, "SystemAdmin");
        if (!assigned.Succeeded)
        {
            return assigned;
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return IdentityResult.Success;
    }
}
