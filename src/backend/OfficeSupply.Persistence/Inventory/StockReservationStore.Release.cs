using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Persistence.Inventory;

internal sealed partial class StockReservationStore
{
    private const string ReleaseOperation = "consolidations.reservations.release";

    public Task<StockReservationResult> ReleaseAsync(ReleaseStockReservation command, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => ReleaseOnceAsync(command, token), token);

    private async Task<StockReservationResult> ReleaseOnceAsync(ReleaseStockReservation command, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var key = command.Key.ToString("D");
        await idempotency.LockAsync(command.Actor, ReleaseOperation, key, token);

        if (!(await permissions.GetScopesAsync(command.Actor, RequisitionPermissions.Consolidate, token)).Contains(PermissionScope.All))
            return new(403);
        if (!await RequisitionCancellationBoundary.SupportsReservationsAsync(db, token))
            return new(409, Code: "RESERVATION_SCHEMA_UNSUPPORTED");

        // Read-committed seeks locate the parent without retaining a reservation or line lock ahead of it.
        var locator = await db.Database.SqlQuery<ReservationLocator>($"""
            SELECT r.RequisitionItemId, i.RequisitionId
            FROM [inventory].[StockReservations] AS r WITH (READCOMMITTEDLOCK, FORCESEEK)
            JOIN [procurement].[RequisitionItems] AS i WITH (READCOMMITTEDLOCK, FORCESEEK)
                ON r.RequisitionItemId=i.Id
            WHERE r.Id={command.ReservationId}
            """).SingleOrDefaultAsync(token);
        if (locator is null ||
            await RequisitionWriteLocks.ById(db, locator.RequisitionId).AsNoTracking().SingleOrDefaultAsync(token) is not { } requisition ||
            await db.Set<RequisitionItem>().AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == locator.RequisitionItemId && row.RequisitionId == requisition.Id, token) is not { } item ||
            await LockReservationAsync(command.ReservationId, item.Id, token) is not { } reservation)
            return new(404);

        var hash = IdempotencyStore.Hash(new { command.ReservationId, command.Version, command.Reason });
        if (await idempotency.FindActiveUnderKeyLockAsync(command.Actor, ReleaseOperation, key, clock.GetUtcNow(), token) is { } cached)
        {
            return CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash)
                ? new(cached.StatusCode, JsonSerializer.Deserialize<StockReservationData>(cached.ResponseJson ?? "null") ??
                    throw new InvalidOperationException("The release replay has no response."))
                : new(409, Code: "IDEMPOTENCY_CONFLICT");
        }

        if (!RowVersions.Matches(db, reservation, command.Version))
            return new(412, Code: "CONCURRENCY_CONFLICT");
        if (requisition.Status != RequisitionStatus.Approved)
            return new(409, Code: "INVALID_STATE");

        var quantity = reservation.ActiveHeld;
        if (quantity == 0m)
            return new(409, Code: "RESERVATION_EXHAUSTED");
        var balance = await StockBalanceWriteLocks.ByKeyAsync(db, reservation.WarehouseId, item.ProductId, token);
        if (!RequisitionQuantity.IsValid(quantity) || balance is null || quantity > balance.Reserved ||
            balance.Reserved != await HeldForStockAsync(reservation.WarehouseId, item.ProductId, token))
            return new(409, Code: "STOCK_RESERVATION_INCONSISTENT");

        var now = clock.GetUtcNow();
        var before = ReleaseSnapshot(reservation, balance);
        reservation.ReleaseAll(now, command.Actor);
        balance.ReleaseReserved(quantity, now, command.Actor);
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = command.Actor,
            Action = ReleaseOperation,
            ResourceType = nameof(StockReservation),
            ResourceId = reservation.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            Reason = command.Reason,
            BeforeJson = JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(new
            {
                RequisitionId = requisition.Id,
                RequisitionItemId = item.Id,
                reservation.WarehouseId,
                item.ProductId,
                Released = quantity,
                State = ReleaseSnapshot(reservation, balance)
            })
        });

        try
        {
            await db.SaveChangesAsync(token);
            var result = new StockReservationData(reservation.Id, item.Id, reservation.WarehouseId,
                reservation.Quantity, reservation.ActiveHeld, RowVersions.Encode(db, reservation),
                reservation.ConsumedQuantity, reservation.ReleasedQuantity);
            idempotency.Record(command.Actor, ReleaseOperation, key, hash, 200, result, reservation.Id, now);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(200, result);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
    }

    private Task<StockReservation?> LockReservationAsync(Guid id, Guid itemId, CancellationToken token)
    {
        var tracked = db.ChangeTracker.Entries<StockReservation>().SingleOrDefault(entry => entry.Entity.Id == id);
        if (tracked is not null)
        {
            if (tracked.State != EntityState.Unchanged)
                throw new InvalidOperationException("The reservation already has pending changes.");
            tracked.State = EntityState.Detached;
        }

        return db.Set<StockReservation>().FromSql($"""
            SELECT * FROM [inventory].[StockReservations] WITH (UPDLOCK, ROWLOCK, INDEX(PK_StockReservations))
            WHERE Id={id} AND RequisitionItemId={itemId}
            """).AsTracking().SingleOrDefaultAsync(token);
    }

    private static object ReleaseSnapshot(StockReservation reservation, StockBalance balance) =>
        new
        {
            reservation.Quantity,
            reservation.ConsumedQuantity,
            reservation.ReleasedQuantity,
            reservation.ActiveHeld,
            balance.OnHand,
            balance.Reserved,
            balance.Available
        };

    private sealed record ReservationLocator(Guid RequisitionItemId, Guid RequisitionId);
}
