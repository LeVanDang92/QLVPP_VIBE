using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.DocumentNumbering;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Suppliers;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Suppliers;

internal sealed partial class QuotationStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IDocumentNumberGenerator numbers, IdempotencyStore idempotency, TimeProvider clock) : IQuotationStore
{
    private const string CreateOperation = "quotation.create";
    private const string UpdateOperation = "quotation.update";
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public async Task<AdministrationPage<QuotationSummary>?> ListAsync(Guid actorId, QuotationQuery query, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        if (!await HasAllAsync(actorId, QuotationPermissions.Manage, token)) return null;

        var rows = Summaries();
        if (query.SupplierId is { } supplierId) rows = rows.Where(row => row.SupplierId == supplierId);
        if (query.Status is { } status) rows = rows.Where(row => row.Status == status);
        if (query.From is { } from) rows = rows.Where(row => row.ValidUntil >= from);
        if (query.To is { } to) rows = rows.Where(row => row.ValidUntil < to);
        if (query.Search is { Length: > 0 } search)
            rows = rows.Where(row => row.Number.Contains(search) || row.SupplierCode.Contains(search) || row.SupplierName.Contains(search));
        if (query.ProductId is { } productId)
            rows = rows.Where(row => db.Set<QuotationItem>().Any(line => line.QuotationId == row.Id && line.ProductId == productId));

        var count = await rows.CountAsync(token);
        var items = await rows.OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(token);
        await transaction.CommitAsync(token);
        return new(items, query.Page, query.PageSize, count);
    }

    public async Task<QuotationResult> FindAsync(Guid actorId, Guid id, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        if (!await HasAllAsync(actorId, QuotationPermissions.Manage, token)) return new(403);
        var prices = await HasAllAsync(actorId, QuotationPermissions.ViewPrices, token);
        var data = await DetailAsync(id, prices, token);
        await transaction.CommitAsync(token);
        return data is null ? new(404) : new(200, data);
    }

    public Task<QuotationResult> WriteAsync(QuotationChange change, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, () => WriteOnceAsync(change, token), token);

    private async Task<QuotationResult> WriteOnceAsync(QuotationChange change, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var key = change.Key?.ToString("D");
        if (key is not null) await idempotency.LockAsync(change.ActorId, CreateOperation, key, token);
        if (!await HasWriteAccessAsync(change.ActorId, token))
            return new(403);

        var draft = change.Draft;
        var hash = key is null ? null : DraftHash(draft);
        if (key is not null && hash is not null &&
            await idempotency.FindActiveUnderKeyLockAsync(change.ActorId, CreateOperation, key, clock.GetUtcNow(), token) is { } cached)
        {
            if (!CryptographicOperations.FixedTimeEquals(hash, cached.RequestHash))
                return new(409, Code: "IDEMPOTENCY_CONFLICT");
            var replay = JsonSerializer.Deserialize<QuotationData>(cached.ResponseJson ?? "null") ??
                throw new InvalidOperationException("The quotation replay has no response.");
            return new(cached.StatusCode, replay);
        }

        var quotation = change.Id is { } id ? await LockAsync(db, id, token) : null;
        if (change.Id is not null && quotation is null) return new(404);
        if (quotation is not null && !RowVersions.Matches(db, quotation, change.Version))
            return new(412, Code: "CONCURRENCY_CONFLICT");
        if (quotation is { Status: not QuotationStatus.Draft }) return new(409, Code: "INVALID_STATE");

        if (quotation?.SupplierId != draft.SupplierId &&
            !await db.Suppliers.AnyAsync(row => row.Id == draft.SupplierId && row.IsActive, token))
            return new(400, Code: "QUOTATION_SUPPLIER_INELIGIBLE");
        var resolved = await ResolveLinesAsync(draft.Lines, quotation, token);
        if (resolved is null) return new(400, Code: "QUOTATION_LINE_INELIGIBLE");

        var creating = quotation is null;
        var before = quotation is null ? null : AuditSnapshot(quotation);
        var now = clock.GetUtcNow().ToUniversalTime();
        draft = draft with { Lines = resolved };
        if (quotation is null)
        {
            var date = BusinessDate(now);
            var number = await numbers.GenerateAsync(DocumentType.Quotation, date, change.ActorId, token);
            quotation = new Quotation(number, draft, now, change.ActorId);
            db.Add(quotation);
        }
        else
        {
            db.RemoveRange(quotation.ReplaceDraft(draft, now, change.ActorId));
            // The header version covers child mutations even when the clock returns the same instant.
            db.Entry(quotation).Property(row => row.UpdatedAt).IsModified = true;
        }

        db.AuditLogs.Add(new AuditLog
        {
            ActorId = change.ActorId,
            Action = creating ? CreateOperation : UpdateOperation,
            ResourceType = nameof(Quotation),
            ResourceId = quotation.Id,
            OccurredAt = now,
            CorrelationId = change.CorrelationId,
            BeforeJson = before,
            AfterJson = AuditSnapshot(quotation)
        });

        try
        {
            await db.SaveChangesAsync(token);
            var response = await DetailAsync(quotation.Id, true, token) ??
                throw new InvalidOperationException("The written quotation is missing.");
            var status = creating ? 201 : 200;
            if (key is not null && hash is not null)
            {
                idempotency.Record(change.ActorId, CreateOperation, key, hash, status, response, quotation.Id, now);
                await db.SaveChangesAsync(token);
            }
            await transaction.CommitAsync(token);
            return new(status, response);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(412, Code: "CONCURRENCY_CONFLICT");
        }
    }

    internal static Task<Quotation?> LockAsync(OfficeSupplyDbContext context, Guid id, CancellationToken token) =>
        context.Set<Quotation>().FromSql($"""
            SELECT * FROM [supplier].[Quotations] WITH (UPDLOCK, ROWLOCK, INDEX(PK_Quotations)) WHERE [Id] = {id}
            """).Include(row => row.Items).SingleOrDefaultAsync(token);

    private async Task<QuotationLine[]?> ResolveLinesAsync(IReadOnlyList<QuotationLine> lines,
        Quotation? quotation, CancellationToken token)
    {
        var previous = quotation?.Items.ToDictionary(line => line.ProductId) ?? [];
        var result = new List<QuotationLine>(lines.Count);
        foreach (var batch in lines.Chunk(500))
        {
            var ids = batch.Select(line => line.ProductId).ToArray();
            var products = await (from product in db.Products.AsNoTracking()
                                  join unit in db.UnitsOfMeasure.AsNoTracking() on product.UnitOfMeasureId equals unit.Id
                                  where ids.Contains(product.Id)
                                  select new { product.Id, product.UnitOfMeasureId, Active = product.IsActive && unit.IsActive })
                .ToDictionaryAsync(product => product.Id, token);
            foreach (var line in batch)
            {
                if (!products.TryGetValue(line.ProductId, out var product)) return null;
                if (previous.TryGetValue(line.ProductId, out var old))
                {
                    if ((!product.Active || old.UnitOfMeasureId != product.UnitOfMeasureId) &&
                        (old.Quantity != line.Quantity || old.UnitPrice != line.UnitPrice)) return null;
                    result.Add(line with { UnitOfMeasureId = old.UnitOfMeasureId });
                }
                else
                {
                    if (!product.Active) return null;
                    result.Add(line with { UnitOfMeasureId = product.UnitOfMeasureId });
                }
            }
        }
        return result.ToArray();
    }

    private async Task<bool> HasAllAsync(Guid actorId, string permission, CancellationToken token) =>
        (await permissions.GetScopesAsync(actorId, permission, token)).Contains(PermissionScope.All);

    private async Task<bool> HasWriteAccessAsync(Guid actorId, CancellationToken token) =>
        await HasAllAsync(actorId, QuotationPermissions.Manage, token) &&
        await HasAllAsync(actorId, QuotationPermissions.ViewPrices, token);

    private static DateOnly BusinessDate(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Vietnam).DateTime);

    private IQueryable<QuotationSummary> Summaries() =>
        from row in db.Set<Quotation>().AsNoTracking()
        join supplier in db.Suppliers.AsNoTracking() on row.SupplierId equals supplier.Id
        select new QuotationSummary
        {
            Id = row.Id,
            Number = row.Number,
            SupplierId = row.SupplierId,
            SupplierCode = supplier.Code,
            SupplierName = supplier.Name,
            Status = row.Status,
            ValidUntil = row.ValidUntil,
            Currency = row.Currency,
            LineCount = row.Items.Count,
            CreatedAt = row.CreatedAt,
            UpdatedAt = row.UpdatedAt,
            Version = EF.Property<byte[]>(row, "RowVersion")
        };

    private async Task<QuotationData?> DetailAsync(Guid id, bool prices, CancellationToken token)
    {
        var header = await Summaries().SingleOrDefaultAsync(row => row.Id == id, token);
        if (header is null) return null;
        var notes = await db.Set<Quotation>().AsNoTracking().Where(row => row.Id == id).Select(row => row.Notes).SingleAsync(token);
        var items = await (from line in db.Set<QuotationItem>().AsNoTracking()
                           join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
                           join unit in db.UnitsOfMeasure.AsNoTracking() on line.UnitOfMeasureId equals unit.Id
                           where line.QuotationId == id
                           orderby line.Id
                           select new QuotationItemData(line.Id, line.ProductId, product.Code, product.Name,
                               line.UnitOfMeasureId, unit.Code, line.Quantity, prices ? line.UnitPrice : null)).ToArrayAsync(token);
        return new(header, notes, items);
    }

    private static byte[] DraftHash(QuotationDraft draft) => IdempotencyStore.Hash(new
    {
        draft.SupplierId,
        draft.ValidUntil,
        draft.Currency,
        draft.Notes,
        Lines = draft.Lines.OrderBy(line => line.ProductId).Select(line => new
        {
            line.ProductId,
            Quantity = line.Quantity.ToString("F3", CultureInfo.InvariantCulture),
            UnitPrice = line.UnitPrice.ToString("F4", CultureInfo.InvariantCulture)
        })
    });

    private static string AuditSnapshot(Quotation quotation) => JsonSerializer.Serialize(new
    {
        quotation.Number,
        quotation.SupplierId,
        quotation.Status,
        quotation.ValidUntil,
        quotation.Currency,
        Lines = quotation.Items.Select(line => new { line.Id, line.ProductId, line.UnitOfMeasureId, line.Quantity })
    });
}
