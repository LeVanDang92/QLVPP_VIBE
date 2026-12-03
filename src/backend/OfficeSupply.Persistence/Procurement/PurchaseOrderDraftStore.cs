using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.DocumentNumbering;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class PurchaseOrderDraftStore(OfficeSupplyDbContext db, IPurchaseOrderStore orders,
    IPermissionReader permissions, IDocumentNumberGenerator numbers, ISupplierPriceStore prices, IdempotencyStore idempotency,
    TimeProvider clock) : IPurchaseOrderDraftStore
{
    private const string CreateOperation = "purchase-order.create";
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public Task<PurchaseOrderResult> WriteAsync(PurchaseOrderChange command, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => WriteOnceAsync(command, token), token);

    private async Task<PurchaseOrderResult> WriteOnceAsync(PurchaseOrderChange command, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var draft = command.Draft;
        var key = command.Key?.ToString("D");
        if (key is not null) await idempotency.LockAsync(command.Actor, CreateOperation, key, token);
        if (!await HasAllAsync(command.Actor, PurchaseOrderPermissions.Manage, token) ||
            !await HasAllAsync(command.Actor, SupplierPricePermissions.View, token))
            return new(403);
        var quoteAccess = await HasAllAsync(command.Actor, QuotationPermissions.Manage, token);
        if (!quoteAccess && draft.Items.Any(item => item.QuotationItemId.HasValue)) return new(403);

        var hash = key is null ? null : IdempotencyStore.Hash(new
        {
            draft.SupplierId,
            draft.WarehouseId,
            draft.Currency,
            draft.ExpectedDate,
            draft.Notes,
            Items = draft.Items.Select(item => new
            {
                item.ProductId,
                item.QuotationItemId,
                item.PriceId,
                Quantity = item.Quantity.ToString("F3", CultureInfo.InvariantCulture),
                Allocations = item.Allocations.Select(row => new
                {
                    row.RequisitionItemId,
                    Quantity = row.Quantity.ToString("F3", CultureInfo.InvariantCulture)
                })
            })
        });
        if (key is not null && hash is not null &&
            await idempotency.FindActiveUnderKeyLockAsync(command.Actor, CreateOperation, key, clock.GetUtcNow(), token) is { } prior)
        {
            if (!CryptographicOperations.FixedTimeEquals(hash, prior.RequestHash))
                return new(409, "IDEMPOTENCY_CONFLICT");
            var detail = JsonSerializer.Deserialize<PurchaseOrderDetail>(prior.ResponseJson ?? "null") ??
                throw new InvalidOperationException("The purchase order replay has no response.");
            return new(prior.StatusCode, Detail: detail);
        }

        if (!await RequisitionCancellationBoundary.SupportsDraftPurchasingAsync(db, token))
            return new(409, "DEMAND_COVERAGE_SCHEMA_UNSUPPORTED");

        var oldDemandIds = command.Id is { } id ? await LocateDemandAsync(id, token) : [];
        var parents = await LockDemandRootsAsync(oldDemandIds.Concat(DemandIds(draft)).Distinct().ToArray(), token);
        var order = command.Id is { } orderId ? await LockOrderAsync(orderId, token) : null;
        if (command.Id.HasValue && order is null) return new(404);
        if (order is not null && !RowVersions.Matches(db, order, command.Version)) return new(412, "CONCURRENCY_CONFLICT");
        if (order is { Status: not PurchaseOrderStatus.Draft } || order?.OrderedAt is not null ||
            order?.Items.SelectMany(row => row.Allocations).Any(row => row.ReceivedQuantity != 0 || row.CancelledQuantity != 0) == true)
            return new(409, "INVALID_STATE");
        if (order is not null && (order.SupplierId != draft.SupplierId || order.WarehouseId != draft.WarehouseId || order.Currency != draft.Currency))
            return new(409, "PO_HEADER_IMMUTABLE");
        if (order is not null && !oldDemandIds.ToHashSet().SetEquals(DemandIds(order)))
            return new(412, "CONCURRENCY_CONFLICT");
        var demand = parents is null ? "PO_DEMAND_INELIGIBLE" : await ValidateDemandAsync(draft, parents, token);
        if (demand is not null) return new(409, demand);

        if (!await MasterDataEligibleAsync(draft, token))
            return new(409, "PO_MASTER_DATA_INELIGIBLE");

        var now = clock.GetUtcNow().ToUniversalTime();
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Vietnam).DateTime);
        var (lines, priceError) = await ResolvePricesAsync(command.Actor, draft, order, day, token);
        if (lines is null) return new(409, priceError);
        var resolved = new PurchaseOrderDraft(draft.SupplierId, draft.WarehouseId, draft.Currency, draft.ExpectedDate, draft.Notes, lines);
        if (await orders.CheckDraftReferencesAsync(resolved, token) is not null) return new(409, "PO_SOURCE_INELIGIBLE");
        try { _ = PurchaseOrderMoney.Total(lines); }
        catch (OverflowException) { return new(400, "PO_AMOUNT_OVERFLOW"); }

        var creating = order is null;
        var before = order is null ? null : AuditSnapshot(order);
        if (order is null)
        {
            var number = await numbers.GenerateAsync(DocumentType.PurchaseOrder, day, command.Actor, token);
            order = orders.StageDraft(number, resolved, now, command.Actor);
        }
        else
        {
            var (_, removed) = order.ReplaceDraftItems(lines, now, command.Actor);
            db.RemoveRange(removed.SelectMany(item => item.Allocations).ToArray());
            db.RemoveRange(removed);
            order.UpdateDraftHeader(draft.ExpectedDate, draft.Notes, now, command.Actor);
            db.Entry(order).Property(row => row.UpdatedAt).IsModified = true;
        }
        var allocations = draft.Items.ToDictionary(row => row.ProductId, row => row.Allocations);
        db.RemoveRange(order.ReplaceDraftAllocations(allocations, now, command.Actor));

        db.AuditLogs.Add(new AuditLog
        {
            ActorId = command.Actor,
            Action = creating ? CreateOperation : "purchase-order.update",
            ResourceType = nameof(PurchaseOrder),
            ResourceId = order.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            BeforeJson = before,
            AfterJson = AuditSnapshot(order)
        });

        try
        {
            await db.SaveChangesAsync(token);
            var detail = await ReadDetailAsync(order.Id, true, true, quoteAccess, token)
                ?? throw new InvalidOperationException("The persisted purchase order is missing.");
            var status = creating ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(command.Actor, CreateOperation, key, hash, status, detail, order.Id, now);
                await db.SaveChangesAsync(token);
            }
            await transaction.CommitAsync(token);
            return new(status, Detail: detail);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, "CONCURRENCY_CONFLICT");
        }
    }

    private Task<bool> HasAllAsync(Guid actor, string key, CancellationToken token) => HasScopeAsync(actor, key, PermissionScope.All, token);

    private IQueryable<PurchaseOrder> OrderRootForUpdate(Guid id) =>
        db.Set<PurchaseOrder>().FromSql($"""
            SELECT * FROM [procurement].[PurchaseOrders] WITH (UPDLOCK, ROWLOCK, INDEX(PK_PurchaseOrders)) WHERE [Id]={id}
            """);

    private Task<PurchaseOrder?> LockOrderAsync(Guid id, CancellationToken token) =>
        OrderRootForUpdate(id).Include(row => row.Items).ThenInclude(row => row.Allocations).SingleOrDefaultAsync(token);

    private async Task<bool> MasterDataEligibleAsync(PurchaseOrderDraftInput draft, CancellationToken token) =>
        await db.Suppliers.AnyAsync(row => row.Id == draft.SupplierId && row.IsActive, token) &&
        await db.Warehouses.AnyAsync(row => row.Id == draft.WarehouseId && row.IsActive && row.DepartmentId == null, token);

    private async Task<bool> HasScopeAsync(Guid actor, string key, PermissionScope scope, CancellationToken token) =>
        (await permissions.GetScopesAsync(actor, key, token)).Contains(scope);

    private static string AuditSnapshot(PurchaseOrder order) => JsonSerializer.Serialize(new
    {
        order.Number,
        order.SupplierId,
        order.WarehouseId,
        order.ExpectedDate,
        Items = order.Items.OrderBy(item => item.ProductId).Select(item => new
        {
            item.Id,
            item.ProductId,
            item.Quantity,
            Allocations = item.Allocations.OrderBy(a => a.RequisitionItemId).Select(a => new { a.Id, a.RequisitionItemId, a.Quantity })
        })
    });
}
