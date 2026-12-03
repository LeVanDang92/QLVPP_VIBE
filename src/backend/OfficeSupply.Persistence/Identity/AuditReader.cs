using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Persistence.Procurement;

namespace OfficeSupply.Persistence.Identity;

internal sealed class AuditReader(OfficeSupplyDbContext db) : IAuditReader
{
    public async Task<AdministrationPage<AdministrationAuditEntry>> ReadAsync(int page, int size, string? search, CancellationToken token)
    {
        var query = db.AuditLogs.AsNoTracking().Where(log =>
            search == null || log.Action.Contains(search) || log.ResourceType.Contains(search) || log.CorrelationId.Contains(search));
        var count = await query.CountAsync(token);
        var items = await query.OrderByDescending(log => log.OccurredAt).ThenBy(log => log.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(log => new AdministrationAuditEntry(log.Id, log.ActorId, log.Action, log.ResourceType, log.ResourceId,
                log.OccurredAt, log.CorrelationId, log.BeforeJson,
                log.Action == PurchaseOrderDraftStore.ConfirmOperation ? null : log.AfterJson, log.Reason)).ToArrayAsync(token);
        return new(items, page, size, count);
    }
}
