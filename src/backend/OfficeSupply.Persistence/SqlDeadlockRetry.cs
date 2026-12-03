using Microsoft.Data.SqlClient;

namespace OfficeSupply.Persistence;

internal static class SqlDeadlockRetry
{
    // The caller owns the full idempotent transaction. SQL Server rolls back a deadlock victim.
    internal static async Task<TResult> RunAsync<TResult>(OfficeSupplyDbContext db, Func<Task<TResult>> action, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception error) when (attempt <= 2 && error.GetBaseException() is SqlException { Number: 1205 })
            {
                db.ChangeTracker.Clear();
                await Task.Delay(TimeSpan.FromMilliseconds(25 * attempt), token);
            }
        }
    }
}
