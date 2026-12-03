using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class PurchaseOrderDraftStore
{
    private const string CancelOperation = "purchase-order.cancel";

    public Task<PurchaseOrderResult> CancelAsync(CancelPurchaseOrder command, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => CancelOnceAsync(command, token), token);

    private async Task<PurchaseOrderResult> CancelOnceAsync(CancelPurchaseOrder command, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var key = command.Key.ToString("D");
        await idempotency.LockAsync(command.Actor, CancelOperation, key, token);
        if (!await HasAllAsync(command.Actor, PurchaseOrderPermissions.Manage, token))
            return new(403);
        var priceAccess = await HasAllAsync(command.Actor, SupplierPricePermissions.View, token);
        var quoteAccess = priceAccess && await HasAllAsync(command.Actor, QuotationPermissions.Manage, token);
        var hash = IdempotencyStore.Hash(new { Operation = CancelOperation, command.Id, command.Version, command.Reason });
        if (await idempotency.FindActiveUnderKeyLockAsync(command.Actor, CancelOperation, key, clock.GetUtcNow(), token) is { } cached)
        {
            if (!CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash))
                return new(409, "IDEMPOTENCY_CONFLICT");

            var result = JsonSerializer.Deserialize<PurchaseOrderDetail>(cached.ResponseJson ?? "null") ??
                throw new InvalidOperationException("The purchase order cancellation replay has no response.");
            return new(cached.StatusCode, Detail: RedactCancellation(result, priceAccess, quoteAccess));
        }

        // Until Sprint 6 there is no receipt store. The migration and object allowlist
        // proves this phase has no receipt tables and rejects versions we cannot inspect.
        if (await RequisitionCancellationBoundary.ReadSchemaAsync(db, token) != RequisitionCancellationBoundary.PurchaseAllocationSchema)
            return new(409, "PO_DOWNSTREAM_BLOCKED");

        var demandIds = await LocateDemandAsync(command.Id, token);
        var parents = await LockDemandRootsAsync(demandIds, token);
        var order = await LockOrderAsync(command.Id, token);
        if (order is null) return new(404);
        if (!RowVersions.Matches(db, order, command.Version) || !demandIds.ToHashSet().SetEquals(DemandIds(order)))
            return new(412, "CONCURRENCY_CONFLICT");
        if (!order.CanCancel) return new(409, "INVALID_STATE");

        var confirmed = order.Status == PurchaseOrderStatus.Confirmed;
        var allocations = order.Items.SelectMany(item => item.Allocations).OrderBy(row => row.Id).ToArray();
        if (allocations.Any(row => row.ReceivedQuantity != 0m)) return new(409, "PO_DOWNSTREAM_BLOCKED");
        if (parents is null || allocations.Any(row => !row.HasConsistentCounters || (!confirmed && row.CancelledQuantity != 0m)))
            return new(409, "DEMAND_COVERAGE_INCONSISTENT");

        if (confirmed && !await CanReleaseCoverageAsync(order, demandIds, parents, token))
            return new(409, "DEMAND_COVERAGE_INCONSISTENT");

        var now = clock.GetUtcNow();
        var previousStatus = order.Status.ToString();
        var before = allocations.Select(row => new
        {
            row.Id,
            row.ReceivedQuantity,
            row.CancelledQuantity,
            ReleasedCoverage = confirmed ? row.Outstanding : 0m
        }).ToDictionary(row => row.Id);
        order.Cancel(now, command.Actor);
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = command.Actor,
            Action = CancelOperation,
            ResourceType = nameof(PurchaseOrder),
            ResourceId = order.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            Reason = command.Reason,
            BeforeJson = JsonSerializer.Serialize(new { Status = previousStatus }),
            AfterJson = JsonSerializer.Serialize(new
            {
                Status = order.Status.ToString(),
                order.Number,
                order.OrderedAt,
                Allocations = allocations.Select(row => new
                {
                    row.Id,
                    row.PurchaseOrderItemId,
                    row.RequisitionItemId,
                    row.Quantity,
                    PreviousReceivedQuantity = before[row.Id].ReceivedQuantity,
                    PreviousCancelledQuantity = before[row.Id].CancelledQuantity,
                    row.ReceivedQuantity,
                    row.CancelledQuantity,
                    before[row.Id].ReleasedCoverage
                })
            })
        });

        try
        {
            await db.SaveChangesAsync(token);
            var detail = await ReadDetailAsync(order.Id, true, priceAccess, quoteAccess, token) ??
                throw new InvalidOperationException("The cancelled purchase order is missing.");
            idempotency.Record(command.Actor, CancelOperation, key, hash, 200, detail, order.Id, now);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(200, Detail: detail);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, "CONCURRENCY_CONFLICT");
        }
    }

    private async Task<bool> CanReleaseCoverageAsync(PurchaseOrder order, Guid[] demandIds, Guid[] parents, CancellationToken token)
    {
        if (order.Items.Count == 0 || order.Items.Any(item => item.Allocations.Sum(row => row.Quantity) != item.Quantity))
            return false;

        var released = order.Items.SelectMany(item => item.Allocations.Select(row => new { item.ProductId, Allocation = row }))
            .ToLookup(row => row.Allocation.RequisitionItemId);
        var current = await DemandCoverageRows(demandIds).ToArrayAsync(token);
        return current.Length == demandIds.Length && current.All(row =>
        {
            var releases = released[row.Item.Id];
            return parents.Contains(row.Item.RequisitionId) &&
                releases.All(link => link.ProductId == row.Item.ProductId) &&
                row.TryGetShortage(out _) && row.Open >= releases.Sum(link => link.Allocation.Outstanding);
        });
    }

    private static PurchaseOrderDetail RedactCancellation(PurchaseOrderDetail detail, bool priceAccess, bool quoteAccess)
    {
        if (quoteAccess) return detail;

        return detail with
        {
            TotalAmount = priceAccess ? detail.TotalAmount : null,
            Items = detail.Items.Select(item => item with
            {
                UnitPrice = priceAccess ? item.UnitPrice : null,
                LineAmount = priceAccess ? item.LineAmount : null,
                PriceId = priceAccess ? item.PriceId : null,
                QuotationItemId = null
            }).ToArray()
        };
    }
}
