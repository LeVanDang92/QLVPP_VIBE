using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Suppliers;

internal sealed partial class QuotationStore
{
    private const string LifecycleOperation = "quotation.lifecycle";

    public Task<QuotationResult> ChangeStateAsync(ChangeQuotationState change, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => ChangeStateOnceAsync(change, token), token);

    private async Task<QuotationResult> ChangeStateOnceAsync(ChangeQuotationState change, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var key = change.Key.ToString("D");
        await idempotency.LockAsync(change.ActorId, LifecycleOperation, key, token);
        if (!await HasWriteAccessAsync(change.ActorId, token)) return new(403);

        if (await LockAsync(db, change.Id, token) is not { } quotation) return new(404);
        var action = change.Action.ToString();
        var hash = IdempotencyStore.Hash(new
        {
            change.Id,
            Action = action,
            change.Version,
            change.Reason
        });
        if (await idempotency.FindActiveUnderKeyLockAsync(change.ActorId, LifecycleOperation, key, clock.GetUtcNow(), token) is { } cached)
        {
            if (!CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash))
                return new(409, Code: "IDEMPOTENCY_CONFLICT");
            var replay = JsonSerializer.Deserialize<QuotationData>(cached.ResponseJson ?? "null") ??
                throw new InvalidOperationException("The quotation lifecycle replay has no response.");
            return new(cached.StatusCode, replay);
        }

        if (!RowVersions.Matches(db, quotation, change.Version)) return new(412, Code: "CONCURRENCY_CONFLICT");
        if (!quotation.CanApply(change.Action)) return new(409, Code: "INVALID_STATE");
        if (Quotation.RequiresCurrentEligibility(change.Action) && !await IsEligibleAsync(quotation, token))
            return new(409, Code: "QUOTATION_MASTER_DATA_INELIGIBLE");

        var previousStatus = quotation.Status;
        var now = clock.GetUtcNow().ToUniversalTime();
        if (quotation.Apply(change.Action, BusinessDate(now), now, change.ActorId) is { } error)
        {
            return new(409, Code: error switch
            {
                QuotationActionError.Incomplete => "QUOTATION_INCOMPLETE",
                QuotationActionError.Expired => "QUOTATION_EXPIRED",
                _ => "INVALID_STATE"
            });
        }

        db.AuditLogs.Add(new AuditLog
        {
            ActorId = change.ActorId,
            Action = "quotation." + action.ToLowerInvariant(),
            ResourceType = nameof(Quotation),
            ResourceId = quotation.Id,
            OccurredAt = now,
            CorrelationId = change.CorrelationId,
            Reason = change.Reason,
            BeforeJson = JsonSerializer.Serialize(new { Status = previousStatus.ToString() }),
            AfterJson = JsonSerializer.Serialize(new { Status = quotation.Status.ToString() })
        });

        try
        {
            await db.SaveChangesAsync(token);
            var response = await DetailAsync(quotation.Id, true, token) ??
                throw new InvalidOperationException("The transitioned quotation is missing.");
            idempotency.Record(change.ActorId, LifecycleOperation, key, hash, 200, response, quotation.Id, now);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(200, response);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
    }

    private async Task<bool> IsEligibleAsync(Quotation quotation, CancellationToken token)
    {
        if (!await db.Suppliers.AnyAsync(supplier => supplier.Id == quotation.SupplierId && supplier.IsActive, token))
            return false;

        var eligibleCount = await (from line in db.Set<QuotationItem>()
                                   join product in db.Products on line.ProductId equals product.Id
                                   join unit in db.UnitsOfMeasure on line.UnitOfMeasureId equals unit.Id
                                   where line.QuotationId == quotation.Id && product.IsActive && unit.IsActive &&
                                       line.UnitOfMeasureId == product.UnitOfMeasureId
                                   select line.Id).CountAsync(token);
        return eligibleCount == quotation.Items.Count;
    }
}
