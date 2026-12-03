using System.Data;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.DocumentNumbering;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.OrderCycles;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Application.Outbox;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class RequisitionStore(OfficeSupplyDbContext db, IPermissionReader permissions,
    IDocumentNumberGenerator numbers, IdempotencyStore idempotency, TimeProvider clock, IOutboxWriter outbox) : IRequisitionStore
{
    public async Task<AdministrationPage<RequisitionData>> ListAsync(RequisitionReadScope scope, RequisitionQuery query, CancellationToken token)
    {
        var rows = Visible(scope)
            .Where(row => query.CycleId == null || row.CycleId == query.CycleId)
            .Where(row => query.DepartmentId == null || row.DepartmentId == query.DepartmentId)
            .Where(row => query.Mine == null || row.RequestedBy == query.Mine)
            .Where(row => query.Status == null || row.Status == query.Status)
            .Where(row => query.Search == null || row.Number.Contains(query.Search));
        if (query.AssignedTo is { } assignee)
        {
            var eligible = EligibleManagers();
            rows = rows.Where(row => row.Status == RequisitionStatus.PendingApproval &&
                row.AssignedApproverId == assignee && row.RequestedBy != assignee &&
                eligible.Any(manager => manager.UserId == assignee && manager.DepartmentId == row.DepartmentId));
        }
        await using var transaction = query.AssignedTo.HasValue
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token)
            : null;
        var count = await rows.CountAsync(token);
        var ordered = query.Sort switch
        {
            "createdAt" => rows.OrderBy(row => row.CreatedAt),
            "number" => rows.OrderBy(row => row.Number),
            "-number" => rows.OrderByDescending(row => row.Number),
            _ => rows.OrderByDescending(row => row.CreatedAt)
        };
        var items = await Project(ordered.ThenBy(row => row.Id).Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)).ToArrayAsync(token);
        if (transaction is not null)
            await transaction.CommitAsync(token);
        return new(items, query.Page, query.PageSize, count);
    }

    public async Task<RequisitionDetail?> FindAsync(RequisitionReadScope scope, Guid id, CancellationToken token)
    {
        await using var read = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var result = await DetailAsync(Visible(scope).Where(row => row.Id == id), id, token);
        await read.CommitAsync(token);
        return result;
    }

    private IQueryable<Requisition> Visible(RequisitionReadScope scope) => db.Set<Requisition>().AsNoTracking()
        .Where(row => scope.All || scope.OwnerId != null && row.RequestedBy == scope.OwnerId ||
            scope.DepartmentId != null && row.DepartmentId == scope.DepartmentId);

    private IQueryable<RequisitionData> Project(IQueryable<Requisition> rows) =>
        from row in rows
        join cycle in db.OrderCycles.AsNoTracking() on row.CycleId equals cycle.Id
        join department in db.Departments.AsNoTracking() on row.DepartmentId equals department.Id
        select new RequisitionData(row.Id, row.Number, row.CycleId, row.DepartmentId, row.RequestedBy, row.Status,
            row.AssignedApproverId, row.SubmittedAt, row.CreatedAt, row.UpdatedAt,
            Convert.ToBase64String(EF.Property<byte[]>(row, "RowVersion")), cycle.Code, department.Code, department.Name);

    private async Task<RequisitionDetail?> DetailAsync(IQueryable<Requisition> rows, Guid id, CancellationToken token)
    {
        var header = await Project(rows).SingleOrDefaultAsync(token);
        if (header is null)
        {
            return null;
        }

        var notes = await rows.Select(row => row.Notes).SingleAsync(token);
        var isDraft = header.Status == RequisitionStatus.Draft;
        var items = await (from row in db.Set<RequisitionItem>().AsNoTracking()
                           join product in db.Products.AsNoTracking() on row.ProductId equals product.Id
                           join unit in db.UnitsOfMeasure.AsNoTracking() on row.UnitOfMeasureId equals unit.Id
                           where row.RequisitionId == id
                           orderby row.CreatedAt, row.Id
                           select new RequisitionItemData(row.Id, row.ProductId, row.Quantity, row.Reason, product.Code,
                               product.Name, unit.Id, unit.Code, unit.Name,
                               isDraft && product.IsActive && unit.IsActive && row.UnitOfMeasureId == product.UnitOfMeasureId))
            .ToArrayAsync(token);
        var history = await db.Set<ApprovalAction>().AsNoTracking().Where(row => row.RequisitionId == id)
            .OrderBy(row => row.OccurredAt).ThenBy(row => row.Id)
            .Select(row => new ApprovalHistoryEntry(row.ActorId, row.FromStatus, row.ToStatus, row.Reason, row.OccurredAt))
            .ToArrayAsync(token);
        return new(header, notes, items, history);
    }
}
