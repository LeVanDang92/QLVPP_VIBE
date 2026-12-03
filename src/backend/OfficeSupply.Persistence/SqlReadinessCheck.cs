using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace OfficeSupply.Persistence;

internal sealed class SqlReadinessCheck(OfficeSupplyDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(dbContext.Database.GetConnectionString()))
        {
            return HealthCheckResult.Unhealthy("SQL Server is not configured.");
        }

        try
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken);
            try
            {
                await using var command = dbContext.Database.GetDbConnection().CreateCommand();
                command.CommandText = "SELECT CONVERT(int, compatibility_level) FROM sys.databases WHERE database_id = DB_ID()";
                if (await command.ExecuteScalarAsync(cancellationToken) is not int compatibilityLevel)
                {
                    return HealthCheckResult.Unhealthy("SQL Server database compatibility level could not be determined.");
                }

                return compatibilityLevel >= OfficeSupplyDbContext.RequiredSqlCompatibilityLevel
                    ? HealthCheckResult.Healthy()
                    : HealthCheckResult.Unhealthy(
                        $"SQL Server database compatibility level {compatibilityLevel} is below the required {OfficeSupplyDbContext.RequiredSqlCompatibilityLevel}.");
            }
            finally
            {
                await dbContext.Database.CloseConnectionAsync();
            }
        }
        catch (DbException)
        {
            return HealthCheckResult.Unhealthy("SQL Server is unavailable or its database metadata could not be read.");
        }
    }
}
