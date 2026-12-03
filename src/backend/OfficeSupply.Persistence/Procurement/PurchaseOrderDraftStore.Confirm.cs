using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence.Identity;
using OfficeSupply.Persistence.Suppliers;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class PurchaseOrderDraftStore
{
    internal const string ConfirmOperation = "purchase-order.confirm";

    public Task<PurchaseOrderResult> ConfirmAsync(ConfirmPurchaseOrder command, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => ConfirmOnceAsync(command, token), token);

    private async Task<PurchaseOrderResult> ConfirmOnceAsync(ConfirmPurchaseOrder command, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var key = command.Key.ToString("D");
        await idempotency.LockAsync(command.Actor, ConfirmOperation, key, token);
        if (!await HasAllAsync(command.Actor, PurchaseOrderPermissions.Manage, token) ||
            !await HasAllAsync(command.Actor, SupplierPricePermissions.View, token))
            return new(403);
        var quoteAccess = await HasAllAsync(command.Actor, QuotationPermissions.Manage, token);

        var hash = IdempotencyStore.Hash(new { Operation = ConfirmOperation, command.Id, command.Version });
        if (await idempotency.FindActiveUnderKeyLockAsync(command.Actor, ConfirmOperation, key, clock.GetUtcNow(), token) is { } cached)
        {
            if (!CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash))
                return new(409, "IDEMPOTENCY_CONFLICT");
            var result = JsonSerializer.Deserialize<PurchaseOrderDetail>(cached.ResponseJson ?? "null") ??
                throw new InvalidOperationException("The purchase order confirmation replay has no response.");
            return !quoteAccess && result.Items.Any(item => item.QuotationItemId.HasValue)
                ? new(403) : new(cached.StatusCode, Detail: result);
        }

        if (!await RequisitionCancellationBoundary.SupportsDraftPurchasingAsync(db, token))
            return new(409, "DEMAND_COVERAGE_SCHEMA_UNSUPPORTED");

        var demandIds = await LocateDemandAsync(command.Id, token);
        var parents = await LockDemandRootsAsync(demandIds, token);
        var order = await LockOrderAsync(command.Id, token);
        if (order is null) return new(404);
        if (!quoteAccess && order.Items.Any(item => item.QuotationItemId.HasValue)) return new(403);
        if (!RowVersions.Matches(db, order, command.Version) || !demandIds.ToHashSet().SetEquals(DemandIds(order)))
            return new(412, "CONCURRENCY_CONFLICT");
        if (order.Status != PurchaseOrderStatus.Draft || order.OrderedAt is not null ||
            order.Items.SelectMany(item => item.Allocations).Any(row => row.ReceivedQuantity != 0m || row.CancelledQuantity != 0m))
            return new(409, "INVALID_STATE");

        var draft = new PurchaseOrderDraftInput(order.SupplierId, order.WarehouseId, order.Currency, order.ExpectedDate,
            order.Notes, order.Items.Select(item => new PurchaseOrderDraftLine(item.ProductId, item.Quantity, item.QuotationItemId,
                item.PriceId, item.Allocations.Select(row => new PurchaseAllocationLine(row.RequisitionItemId, row.Quantity)).ToArray()))
                .ToArray()).Normalize();
        if (draft is null || order.Currency != PurchaseOrderMoney.Currency ||
            order.Items.Any(item => !QuotationDraft.IsValidUnitPrice(item.UnitPrice)))
            return new(409, "INVALID_STATE");
        if (!await MasterDataEligibleAsync(draft, token))
            return new(409, "PO_MASTER_DATA_INELIGIBLE");
        var demandError = parents is null ? "PO_DEMAND_INELIGIBLE" : await ValidateDemandAsync(draft, parents, token);
        if (demandError is not null) return new(409, demandError);

        if (!await LockConfirmationSourcesAsync(order, token)) return new(409, "PO_SOURCE_INELIGIBLE");
        var now = clock.GetUtcNow().ToUniversalTime();
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Vietnam).DateTime);
        var (resolved, sourceError) = await ResolvePricesAsync(command.Actor, draft, order, day, token);
        if (resolved is null) return new(409, sourceError);
        var snapshots = order.Items.ToDictionary(item => item.ProductId);
        if (resolved.Any(line =>
            {
                var item = snapshots[line.ProductId];
                return item.UnitPrice != line.UnitPrice || item.PriceId != line.PriceId || item.QuotationItemId != line.QuotationItemId;
            }))
            return new(409, "PO_PRICE_PREVIEW_CHANGED");
        if (await orders.CheckDraftReferencesAsync(new(order.SupplierId, order.WarehouseId, order.Currency,
                order.ExpectedDate, order.Notes, resolved), token) is not null)
            return new(409, "PO_SOURCE_INELIGIBLE");

        decimal total;
        try { total = PurchaseOrderMoney.Total(resolved); }
        catch (OverflowException) { return new(409, "PO_AMOUNT_OVERFLOW"); }

        order.Confirm(now, command.Actor);
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = command.Actor,
            Action = ConfirmOperation,
            ResourceType = nameof(PurchaseOrder),
            ResourceId = order.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            BeforeJson = JsonSerializer.Serialize(new { Status = nameof(PurchaseOrderStatus.Draft) }),
            AfterJson = JsonSerializer.Serialize(new
            {
                Status = order.Status.ToString(),
                order.Number,
                order.SupplierId,
                order.WarehouseId,
                order.Currency,
                order.OrderedAt,
                TotalAmount = total,
                Items = order.Items.OrderBy(item => item.ProductId).Select(item => new
                {
                    item.Id,
                    item.ProductId,
                    item.Quantity,
                    item.UnitPrice,
                    item.QuotationItemId,
                    item.PriceId,
                    Allocations = item.Allocations.OrderBy(row => row.RequisitionItemId)
                        .Select(row => new { row.Id, row.RequisitionItemId, row.Quantity })
                })
            })
        });

        try
        {
            await db.SaveChangesAsync(token);
            var detail = await ReadDetailAsync(order.Id, true, true, quoteAccess, token) ??
                throw new InvalidOperationException("The confirmed purchase order is missing.");
            idempotency.Record(command.Actor, ConfirmOperation, key, hash, 200, detail, order.Id, now);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(200, Detail: detail);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, "CONCURRENCY_CONFLICT");
        }
    }

    private async Task<bool> LockConfirmationSourcesAsync(PurchaseOrder order, CancellationToken token)
    {
        var quoteItems = order.Items.Where(item => item.QuotationItemId.HasValue)
            .Select(item => item.QuotationItemId.GetValueOrDefault()).Distinct().ToArray();
        var quoteIds = await db.Set<QuotationItem>().FromSqlRaw("""
            SELECT * FROM [supplier].[QuotationItems] WITH (READCOMMITTEDLOCK)
            """).Where(item => quoteItems.Contains(item.Id)).Select(item => item.QuotationId).Distinct().ToArrayAsync(token);
        foreach (var quoteId in quoteIds.Order())
            if (await QuotationStore.LockAsync(db, quoteId, token) is null) return false;

        // All confirmations share the supplier/product/currency lock, including quote-only
        // purchases with no effective-price rows. It also serializes first-purchase evidence.
        foreach (var productId in order.Items.Select(item => item.ProductId).Order())
            await SupplierPriceStore.LockPriceKey(db, new(order.SupplierId, productId, order.Currency))
                .AsNoTracking().Select(row => row.Id).ToArrayAsync(token);
        return true;
    }
}
