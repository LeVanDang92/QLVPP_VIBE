using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Inventory;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Persistence.Inventory;

internal sealed partial class StockReservationStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IdempotencyStore idempotency, TimeProvider clock) : IStockReservationStore
{
    private const string Operation = "consolidations.reservations.create";

    public Task<StockReservationResult> CreateAsync(CreateStockReservation command, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => CreateOnceAsync(command, token), token);

    private async Task<StockReservationResult> CreateOnceAsync(CreateStockReservation command, CancellationToken token)
    {
        // The locator holds no locks that could invert the parent-before-line order.
        var parentId = await db.Set<RequisitionItem>().AsNoTracking().Where(row => row.Id == command.RequisitionItemId)
            .Select(row => (Guid?)row.RequisitionId).SingleOrDefaultAsync(token);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var key = command.Key.ToString("D");
        await idempotency.LockAsync(command.Actor, Operation, key, token);

        if (!(await permissions.GetScopesAsync(command.Actor, RequisitionPermissions.Consolidate, token)).Contains(PermissionScope.All))
            return new(403);

        if (parentId is not { } requisitionId ||
            await RequisitionWriteLocks.ById(db, requisitionId).AsNoTracking().SingleOrDefaultAsync(token) is not { } requisition ||
            await db.Set<RequisitionItem>().AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == command.RequisitionItemId && row.RequisitionId == requisition.Id, token) is not { } item ||
            await db.Warehouses.AsNoTracking().SingleOrDefaultAsync(row => row.Id == command.WarehouseId, token) is not { } warehouse)
            return new(404);

        var schema = await RequisitionCancellationBoundary.ReadSchemaAsync(db, token);
        if (schema < RequisitionCancellationBoundary.ReservationSchema)
            return new(409, Code: "RESERVATION_SCHEMA_UNSUPPORTED");

        var hash = IdempotencyStore.Hash(new
        {
            command.RequisitionItemId,
            command.WarehouseId,
            Quantity = command.Quantity.ToString("F3", CultureInfo.InvariantCulture)
        });
        if (await idempotency.FindActiveUnderKeyLockAsync(command.Actor, Operation, key, clock.GetUtcNow(), token) is { } cached)
        {
            return CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash)
                ? new(cached.StatusCode, JsonSerializer.Deserialize<StockReservationData>(cached.ResponseJson ?? "null") ??
                    throw new InvalidOperationException("The reservation replay has no response."))
                : new(409, Code: "IDEMPOTENCY_CONFLICT");
        }

        if (requisition.Status != RequisitionStatus.Approved)
            return new(409, Code: "INVALID_STATE");
        if (!warehouse.IsCentral || !warehouse.IsActive ||
            !await IsCurrentDemandEligibleAsync(requisition.DepartmentId, item, token))
            return new(409, Code: "RESERVATION_INELIGIBLE");

        // The shared parent lock serializes reservation changes and purchase activation.
        var reservations = ReservationDemandCoverage.LockedDemandRows(db, item.Id);
        var held = await reservations.SumAsync(ReservationDemandCoverage.ActiveQuantity, token);
        var purchases = PurchaseDemandCoverage.Rows(db, schema >= RequisitionCancellationBoundary.PurchaseAllocationSchema);
        var openPurchase = await purchases.Where(row => row.DemandId == item.Id && row.Active)
            .SumAsync(PurchaseDemandCoverage.Outstanding, token);
        if (!new DemandCoverage(0m, held, openPurchase).TryGetShortage(item.Quantity, out var remaining) ||
            await purchases.AnyAsync(row => row.DemandId == item.Id && row.Invalid, token) ||
            await reservations.AnyAsync(ReservationDemandCoverage.InvalidCounters, token))
            return new(409, Code: "DEMAND_COVERAGE_INCONSISTENT");
        if (command.Quantity > remaining)
            return new(409, Code: "ALLOCATION_EXCEEDED");

        var balance = await StockBalanceWriteLocks.ByKeyAsync(db, warehouse.Id, item.ProductId, token);
        if (balance is null || command.Quantity > balance.Available)
            return new(409, Code: "INSUFFICIENT_STOCK");
        if (balance.Reserved != await HeldForStockAsync(warehouse.Id, item.ProductId, token))
            return new(409, Code: "STOCK_RESERVATION_INCONSISTENT");

        var now = clock.GetUtcNow();
        var reservation = new StockReservation(item.Id, warehouse.Id, command.Quantity, now, command.Actor);
        var before = Snapshot(held, remaining, balance);
        balance.Reserve(command.Quantity, now, command.Actor);
        db.Add(reservation);
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = command.Actor,
            Action = Operation,
            ResourceType = nameof(StockReservation),
            ResourceId = reservation.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            BeforeJson = JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(new
            {
                RequisitionId = requisition.Id,
                RequisitionItemId = item.Id,
                WarehouseId = warehouse.Id,
                item.ProductId,
                reservation.Quantity,
                State = Snapshot(held + reservation.Quantity, remaining - reservation.Quantity, balance)
            })
        });

        try
        {
            await db.SaveChangesAsync(token);
            var result = new StockReservationData(reservation.Id, item.Id, warehouse.Id, reservation.Quantity,
                reservation.ActiveHeld, RowVersions.Encode(db, reservation));
            idempotency.Record(command.Actor, Operation, key, hash, 201, result, reservation.Id, now);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(201, result);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(409, Code: "CONCURRENCY_CONFLICT");
        }
    }

    private async Task<bool> IsCurrentDemandEligibleAsync(Guid departmentId, RequisitionItem item, CancellationToken token) =>
        await db.Departments.AsNoTracking().AnyAsync(row => row.Id == departmentId && row.IsActive, token) &&
        await (from product in db.Products.AsNoTracking()
               join unit in db.UnitsOfMeasure.AsNoTracking() on product.UnitOfMeasureId equals unit.Id
               where product.Id == item.ProductId && product.IsActive && unit.IsActive && unit.Id == item.UnitOfMeasureId
               select product.Id).AnyAsync(token);

    // Parent/stock locks already serialize the relevant writers. Ordinary shared reads avoid
    // keeping unrelated reservation index ranges locked until commit.
    private Task<decimal> HeldForStockAsync(Guid warehouseId, Guid productId, CancellationToken token) =>
        db.Database.SqlQuery<decimal>($"""
            SELECT COALESCE(SUM(r.Quantity-r.ConsumedQuantity-r.ReleasedQuantity), 0) AS [Value]
            FROM [procurement].[RequisitionItems] AS i WITH (READCOMMITTEDLOCK, FORCESEEK (IX_RequisitionItems_ProductId (ProductId)))
            JOIN [inventory].[StockReservations] AS r
                WITH (READCOMMITTEDLOCK, FORCESEEK (IX_StockReservations_WarehouseId_RequisitionItemId (WarehouseId, RequisitionItemId)))
                ON r.RequisitionItemId = i.Id
            WHERE r.WarehouseId = {warehouseId} AND i.ProductId = {productId}
            """).SingleAsync(token);

    private static object Snapshot(decimal held, decimal remaining, StockBalance balance) =>
        new { ActiveHeld = held, RemainingDemand = remaining, balance.OnHand, balance.Reserved, balance.Available };
}
