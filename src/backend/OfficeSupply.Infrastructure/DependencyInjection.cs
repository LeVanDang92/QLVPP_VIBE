using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Application.Identity;
using OfficeSupply.Infrastructure.Email;

namespace OfficeSupply.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddScoped<IAccountEmailSender, SmtpAccountEmailSender>();
        return services;
    }
}
