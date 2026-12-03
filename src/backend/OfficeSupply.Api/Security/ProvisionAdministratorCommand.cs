using Microsoft.EntityFrameworkCore;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.Security;

internal static class ProvisionAdministratorCommand
{
    internal static async Task<int> ExecuteAsync(IServiceProvider services, string[] args)
    {
        var password = Environment.GetEnvironmentVariable("QLVPP_BOOTSTRAP_ADMIN_PASSWORD");
        if (args.Length != 4 || args.Skip(1).Any(string.IsNullOrWhiteSpace) || string.IsNullOrEmpty(password))
        {
            Console.Error.WriteLine("Usage: provision-admin <database> <username> <email>. Supply QLVPP_BOOTSTRAP_ADMIN_PASSWORD.");
            return 2;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        if (!string.Equals(db.Database.GetDbConnection().Database, args[1], StringComparison.Ordinal))
        {
            Console.Error.WriteLine("The configured database does not match the explicit target.");
            return 3;
        }

        try
        {
            if ((await db.Database.GetPendingMigrationsAsync()).Any())
            {
                Console.Error.WriteLine("Apply the reviewed migrations before provisioning the initial administrator.");
                return 4;
            }

            var provisioner = scope.ServiceProvider.GetRequiredService<InitialAdministratorProvisioner>();
            var result = await provisioner.CreateAsync(args[2].Trim(), args[3].Trim(), password);
            if (!result.Succeeded)
            {
                Console.Error.WriteLine($"Administrator provisioning failed: {string.Join(", ", result.Errors.Select(error => error.Code))}.");
                return 5;
            }

            Console.WriteLine("Initial administrator provisioned. Password change is required on first use.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Administrator provisioning failed: {exception.GetBaseException().GetType().Name}.");
            return 6;
        }
    }
}
