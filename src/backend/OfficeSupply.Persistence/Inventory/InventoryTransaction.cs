using System.Data;
using System.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Persistence.Inventory;

internal sealed class InventoryTransaction(OfficeSupplyDbContext db, IStockMovementStore ledger, TimeProvider clock)
    : IInventoryTransaction
{
    public async Task StageAsync(IReadOnlyCollection<StockMovement> movements, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(movements);
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("Stock posting requires the caller's active database transaction.");
        if (transaction.GetDbTransaction().IsolationLevel is not
            (IsolationLevel.ReadCommitted or IsolationLevel.RepeatableRead or IsolationLevel.Serializable))
        {
            throw new InvalidOperationException("Stock posting requires ReadCommitted, RepeatableRead or Serializable isolation.");
        }

        if (movements.Count == 0)
        {
            throw new ArgumentException("A physical posting requires at least one movement.", nameof(movements));
        }

        if (movements.Select(movement => (movement.SourceType, movement.SourceItemId, movement.Leg)).Distinct().Count() != movements.Count)
        {
            throw SourceConflict();
        }

        // CLR Guid comparison is the common lock order. Acquire one composite-key seek at a time.
        var groups = movements.GroupBy(movement => (movement.WarehouseId, movement.ProductId))
            .OrderBy(group => group.Key.WarehouseId).ThenBy(group => group.Key.ProductId).ToArray();
        var keys = groups.Select(group => group.Key).ToHashSet();
        var tracked = db.ChangeTracker.Entries<StockBalance>()
            .Where(entry => keys.Contains((entry.Entity.WarehouseId, entry.Entity.ProductId))).ToArray();
        if (tracked.Any(entry => entry.State != EntityState.Unchanged) ||
            db.ChangeTracker.Entries<StockMovement>().Any(entry => entry.State != EntityState.Unchanged))
        {
            throw new InvalidOperationException("Submit the complete posting before staging inventory changes.");
        }

        var balances = new Dictionary<(Guid WarehouseId, Guid ProductId), StockBalance?>();
        foreach (var group in groups)
        {
            var (warehouseId, productId) = group.Key;
            balances.Add(group.Key, await StockBalanceWriteLocks.ByKeyAsync(db, warehouseId, productId, cancellationToken));
        }

        foreach (var movement in movements)
        {
            if (await db.Set<StockMovement>().AsNoTracking().AnyAsync(row => row.SourceType == movement.SourceType &&
                    row.SourceItemId == movement.SourceItemId && row.Leg == movement.Leg, cancellationToken))
            {
                throw SourceConflict();
            }
        }

        var postedAt = clock.GetUtcNow();
        var changes = new List<(StockBalance? Stored, StockBalance Candidate)>();
        foreach (var group in groups)
        {
            var (warehouseId, productId) = group.Key;
            var ordered = group.OrderBy(movement => movement.OccurredAt)
                .ThenBy(movement => new SqlGuid(movement.Id)).ToArray();
            var stored = balances[group.Key];
            if (stored is null && (!await db.Warehouses.AnyAsync(row => row.Id == warehouseId, cancellationToken) ||
                !await db.Products.AnyAsync(row => row.Id == productId, cancellationToken)))
            {
                throw new InventoryPostingException(InventoryPostingException.MissingReference,
                    "The stock key references a missing warehouse or product.");
            }

            var latest = await db.Set<StockMovement>().AsNoTracking()
                .Where(row => row.WarehouseId == warehouseId && row.ProductId == productId)
                .OrderByDescending(row => row.OccurredAt).ThenByDescending(row => row.Id)
                .Select(row => (DateTimeOffset?)row.OccurredAt).FirstOrDefaultAsync(cancellationToken);
            if (stored is null && latest.HasValue)
            {
                throw new InventoryPostingException(InventoryPostingException.MissingBalanceProjection,
                    "Ledger history exists for a missing stock balance.");
            }

            if (latest is { } occurredAt && ordered[0].OccurredAt < occurredAt)
            {
                throw new InventoryPostingException(InventoryPostingException.Backdated,
                    "A movement cannot precede the latest committed movement for its stock key.");
            }

            var candidate = stored ?? StockBalance.CreateZero(warehouseId, productId, postedAt, ordered[0].CreatedBy);
            foreach (var movement in ordered)
            {
                try
                {
                    candidate = candidate.WithPhysicalMovement(movement, postedAt);
                }
                catch (ArgumentOutOfRangeException error)
                {
                    throw new InventoryPostingException(
                        movement.QuantityDelta < 0m ? InventoryPostingException.InsufficientStock : InventoryPostingException.QuantityOverflow,
                        "The resulting on-hand quantity must fit decimal(18,3) and cover reserved stock.", error);
                }
            }

            changes.Add((stored, candidate));
        }

        foreach (var (stored, candidate) in changes)
        {
            if (stored is null)
            {
                db.Add(candidate);
            }
            else
            {
                db.Entry(stored).CurrentValues.SetValues(candidate);
            }
        }

        foreach (var movement in movements)
        {
            ledger.Stage(movement, cancellationToken);
        }
    }

    private static InventoryPostingException SourceConflict() => new(InventoryPostingException.SourceConflict,
        "The durable movement source already exists. Replay must use the owning operation's committed idempotency record.");
}
