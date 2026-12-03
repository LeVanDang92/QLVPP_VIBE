using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Inventory;

namespace OfficeSupply.Persistence.Inventory;

internal static class SqlInventoryPosting
{
    // The callback opens and disposes the owning transaction on every attempt.
    internal static async Task<TResult> RunAsync<TResult>(
        OfficeSupplyDbContext db, Func<Task<TResult>> owningOperation, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("The retry boundary must surround the caller's whole transaction.");
        }

        try
        {
            return await SqlDeadlockRetry.RunAsync(db, owningOperation, cancellationToken);
        }
        catch (Exception error) when (error.GetBaseException() is SqlException { Number: 2601 } sql &&
            sql.Message.Contains("'UX_StockMovements_Source'", StringComparison.Ordinal))
        {
            db.ChangeTracker.Clear();
            throw new InventoryPostingException(InventoryPostingException.SourceConflict,
                "Another operation committed the durable movement source.", error);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }
}
