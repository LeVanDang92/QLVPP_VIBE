using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Suppliers;

internal sealed partial class SupplierPriceStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IdempotencyStore idempotency, IOutboxWriter outbox, TimeProvider clock) : ISupplierPriceStore
{
    private const string Operation = "supplier-price.create";
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public Task<SupplierPriceResult> CreateAsync(CreateSupplierPrice command, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => CreateOnceAsync(command, token), token);

    private async Task<SupplierPriceResult> CreateOnceAsync(CreateSupplierPrice command, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var key = command.IdempotencyKey.ToString("D");
        await idempotency.LockAsync(command.ActorId, Operation, key, token);
        if (!await HasAllAsync(command.ActorId, SupplierPricePermissions.Manage, token)) return new(403);
        var viewPrices = await HasAllAsync(command.ActorId, SupplierPricePermissions.View, token);
        var viewQuotation = viewPrices && await HasAllAsync(command.ActorId, QuotationPermissions.Manage, token);
        var currency = command.Currency ?? QuotationDraft.DefaultCurrency;
        var hash = IdempotencyStore.Hash(new
        {
            command.SupplierId,
            command.ProductId,
            Currency = currency,
            UnitPrice = command.UnitPrice.ToString("F4", CultureInfo.InvariantCulture),
            command.EffectiveFrom,
            command.QuotationItemId,
            command.Reason
        });
        if (await idempotency.FindActiveUnderKeyLockAsync(command.ActorId, Operation, key, clock.GetUtcNow(), token) is { } cached)
        {
            if (!CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash))
                return new(409, Code: "IDEMPOTENCY_CONFLICT");
            var response = JsonSerializer.Deserialize<SupplierPriceData>(cached.ResponseJson ?? "null") ??
                throw new InvalidOperationException("The supplier price replay has no response.");
            return new(cached.StatusCode, Redact(response, viewPrices, viewQuotation));
        }

        Quotation? quotation = null;
        if (command.QuotationItemId is { } itemId)
        {
            if (!viewQuotation) return new(403);
            // Locate the parent without retaining a lock on the child ahead of the quotation lock.
            var parent = await db.Database.SqlQuery<Guid>($"""
                SELECT [QuotationId] AS [Value] FROM [supplier].[QuotationItems] WITH (READCOMMITTEDLOCK) WHERE [Id]={itemId}
                """).SingleOrDefaultAsync(token);
            if (parent == Guid.Empty || await QuotationStore.LockAsync(db, parent, token) is not { } locked)
                return new(409, Code: "PRICE_QUOTATION_INELIGIBLE");
            quotation = locked;
        }

        var priceKey = new SupplierPriceKey(command.SupplierId, command.ProductId, currency);
        var history = await LockPriceKey(db, priceKey).OrderBy(row => row.EffectiveFrom).ToArrayAsync(token);
        if (PeriodsOverlap(history)) return new(409, Code: "PRICE_PERIOD_INCONSISTENT");
        var previous = history.LastOrDefault();
        if (previous is not null && command.EffectiveFrom <= previous.EffectiveFrom)
            return new(409, Code: "PRICE_PERIOD_CONFLICT");

        var currentUnit = await (from product in db.Products
                                 join unit in db.UnitsOfMeasure on product.UnitOfMeasureId equals unit.Id
                                 where product.Id == command.ProductId && product.IsActive && unit.IsActive
                                 select (Guid?)unit.Id).SingleOrDefaultAsync(token);
        if (currentUnit is null ||
            !await db.Suppliers.AnyAsync(row => row.Id == command.SupplierId && row.IsActive, token))
            return new(409, Code: "PRICE_MASTER_DATA_INELIGIBLE");

        var now = clock.GetUtcNow().ToUniversalTime();
        var localNow = TimeZoneInfo.ConvertTime(now, Vietnam).DateTime;
        var today = DateOnly.FromDateTime(localNow);
        if (command.EffectiveFrom < today) return new(409, Code: "PRICE_BACKDATED");
        if (quotation is not null && (quotation.Status != QuotationStatus.Accepted ||
            quotation.SupplierId != command.SupplierId || quotation.Currency != currency || quotation.ValidUntil < today ||
            !quotation.Items.Any(item => item.Id == command.QuotationItemId && item.ProductId == command.ProductId &&
                item.UnitOfMeasureId == currentUnit && item.UnitPrice == command.UnitPrice)))
            return new(409, Code: "PRICE_QUOTATION_INELIGIBLE");

        var before = previous is null ? null : JsonSerializer.Serialize(AuditPrice(previous));
        if (previous is not null && (previous.EffectiveTo is null || previous.EffectiveTo > command.EffectiveFrom))
        {
            previous.CloseAt(command.EffectiveFrom, now, command.ActorId);
            await db.SaveChangesAsync(token);
        }

        var price = new SupplierProductPrice(command.SupplierId, command.ProductId, command.QuotationItemId,
            command.UnitPrice, currency, command.EffectiveFrom, now, command.ActorId);
        db.Add(price);
        db.AuditLogs.Add(new AuditLog
        {
            ActorId = command.ActorId,
            Action = Operation,
            ResourceType = nameof(SupplierProductPrice),
            ResourceId = price.Id,
            OccurredAt = now,
            CorrelationId = command.CorrelationId,
            Reason = command.Reason,
            BeforeJson = before,
            AfterJson = JsonSerializer.Serialize(new
            {
                Previous = previous is null ? null : AuditPrice(previous),
                Current = AuditPrice(price)
            })
        });
        if (previous is not null && previous.UnitPrice != price.UnitPrice)
            await StageEventsAsync(price, command.ActorId, now, localNow, token);

        await db.SaveChangesAsync(token);
        var result = new SupplierPriceData(price.Id, price.SupplierId, price.ProductId, price.QuotationItemId,
            price.Currency, price.UnitPrice, price.EffectiveFrom, price.EffectiveTo, price.CreatedAt, price.UpdatedAt,
            Convert.FromBase64String(RowVersions.Encode(db, price)));
        idempotency.Record(command.ActorId, Operation, key, hash, 201, result, price.Id, now);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return new(201, Redact(result, viewPrices, viewQuotation));
    }

    internal static IQueryable<SupplierProductPrice> LockPriceKey(OfficeSupplyDbContext context, SupplierPriceKey key) =>
        context.Set<SupplierProductPrice>().FromSql($"""
            SELECT * FROM [supplier].[SupplierProductPrices]
            WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(UX_SupplierProductPrices_KeyDate), FORCESEEK)
            WHERE [SupplierId]={key.SupplierId} AND [ProductId]={key.ProductId} AND [Currency]=CONVERT(char(3),{key.Currency})
            """);

    private static bool PeriodsOverlap(IReadOnlyList<SupplierProductPrice> history)
    {
        for (var i = 1; i < history.Count; i++)
            if (history[i - 1].EffectiveTo is null || history[i - 1].EffectiveTo > history[i].EffectiveFrom) return true;
        return false;
    }

    private async Task StageEventsAsync(SupplierProductPrice price, Guid actor, DateTimeOffset now,
        DateTime localNow, CancellationToken token)
    {
        var from = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localNow.AddMonths(-12), Vietnam));
        var purchasing = from user in db.Users
                         join link in db.UserRoles on user.Id equals link.UserId
                         join grant in db.RolePermissions on link.RoleId equals grant.RoleId
                         join permission in db.Permissions on grant.PermissionId equals permission.Id
                         where user.IsActive && !user.MustChangePassword && permission.Key == SupplierPricePermissions.Manage &&
                             grant.Scope == PermissionScope.All
                         select user.Id;
        var departments = db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT r.DepartmentId AS [Value]
            FROM [procurement].[Requisitions] r
            JOIN [procurement].[ApprovalActions] s ON s.RequisitionId=r.Id
            LEFT JOIN [system].[AuditLogs] exact ON exact.Id=s.Id AND exact.Action=N'requisitions.submit'
            OUTER APPLY (
                SELECT TOP (1) a.AfterJson
                FROM [system].[AuditLogs] a
                WHERE exact.Id IS NULL AND a.ResourceId=r.Id AND a.OccurredAt <= s.OccurredAt
                    AND a.Action IN (N'requisition.create', N'requisition.update') AND ISJSON(a.AfterJson)=1
                ORDER BY a.OccurredAt DESC, a.Id DESC
            ) legacy
            WHERE r.Status <> N'Draft' AND s.FromStatus=N'Draft' AND s.ToStatus=N'PendingApproval'
                AND s.OccurredAt >= {from} AND s.OccurredAt <= {now}
                AND (
                    EXISTS (SELECT 1 FROM OPENJSON(CASE WHEN ISJSON(exact.AfterJson)=1 THEN exact.AfterJson END, '$.SubmittedProductIds') ids
                        WHERE TRY_CONVERT(uniqueidentifier, ids.[value])={price.ProductId})
                    OR EXISTS (SELECT 1 FROM OPENJSON(legacy.AfterJson, '$.Items') WITH (ProductId uniqueidentifier '$.ProductId') items
                        WHERE items.ProductId={price.ProductId})
                    OR (exact.Id IS NULL AND legacy.AfterJson IS NULL AND EXISTS (SELECT 1 FROM [procurement].[RequisitionItems] item
                        WHERE item.RequisitionId=r.Id AND item.ProductId={price.ProductId})
                        AND NOT EXISTS (SELECT 1 FROM [procurement].[ApprovalActions] newer WHERE newer.RequisitionId=r.Id
                            AND newer.FromStatus=N'Draft' AND newer.ToStatus=N'PendingApproval' AND newer.OccurredAt > s.OccurredAt))
                )
            """);
        var requesters = from user in db.Users
                         join employee in db.Employees on user.EmployeeId equals (Guid?)employee.Id
                         join department in db.Departments on employee.DepartmentId equals department.Id
                         where user.IsActive && employee.IsActive && department.IsActive && departments.Contains(department.Id)
                         select user.Id;
        var users = await purchasing.Union(requesters).ToArrayAsync(token);
        var available = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(price.EffectiveFrom.ToDateTime(TimeOnly.MinValue), Vietnam));
        foreach (var recipient in users)
        {
            outbox.Stage(new("supplier-price.changed", 1, price.Id, price.Id, recipient, now, actor, available),
                new { price.SupplierId, price.ProductId, price.Currency, price.EffectiveFrom }, token);
        }
    }

    private async Task<bool> HasAllAsync(Guid actor, string permission, CancellationToken token) =>
        (await permissions.GetScopesAsync(actor, permission, token)).Contains(PermissionScope.All);

    private static SupplierPriceData Redact(SupplierPriceData row, bool viewPrices, bool viewQuotation) =>
        row with { UnitPrice = viewPrices ? row.UnitPrice : null, QuotationItemId = viewQuotation ? row.QuotationItemId : null };

    private static object AuditPrice(SupplierProductPrice row) => new
    {
        row.Id,
        row.SupplierId,
        row.ProductId,
        row.Currency,
        row.QuotationItemId,
        row.EffectiveFrom,
        row.EffectiveTo
    };
}
