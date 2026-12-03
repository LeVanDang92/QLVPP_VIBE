using System.Data;
using Microsoft.EntityFrameworkCore;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Domain.Inventory;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Persistence.Procurement;

internal sealed partial class ShortageQueries
{
    public Task<AdministrationPage<ShortageReference>?> OptionsAsync(Guid actor, string kind, string? search, int page, int size, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync<AdministrationPage<ShortageReference>?>(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            if (!await CanReadAsync(actor, token))
                return null;

            var demand = from request in db.Set<Requisition>().AsNoTracking()
                         join item in db.Set<RequisitionItem>().AsNoTracking() on request.Id equals item.RequisitionId
                         where request.Status == RequisitionStatus.Approved
                         select new { request.CycleId, request.DepartmentId, item.ProductId };
            var options = kind switch
            {
                "cycle" => db.OrderCycles.AsNoTracking().Where(row => demand.Any(item => item.CycleId == row.Id))
                    .Select(row => new { row.Id, row.Code, Name = row.Code }),
                "department" => db.Departments.AsNoTracking().Where(row => demand.Any(item => item.DepartmentId == row.Id))
                    .Select(row => new { row.Id, row.Code, row.Name }),
                "product" => db.Products.AsNoTracking().Where(row => demand.Any(item => item.ProductId == row.Id))
                    .Select(row => new { row.Id, row.Code, row.Name }),
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            if (!string.IsNullOrWhiteSpace(search))
                options = options.Where(row => row.Code.Contains(search) || row.Name.Contains(search));
            var result = await ReadPageAsync(options.OrderBy(row => row.Code).ThenBy(row => row.Id)
                .Select(row => new ShortageReference(row.Id, row.Code, row.Name)), page, size, token);
            await transaction.CommitAsync(token);
            return result;
        }, token);

    public Task<ReservationHistoryResult> ReservationsAsync(Guid actor, Guid itemId, int page, int size, CancellationToken token) =>
        SqlDeadlockRetry.RunAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            if (!await CanReadAsync(actor, token))
                return new ReservationHistoryResult(403);
            if (!await RequisitionCancellationBoundary.SupportsReservationsAsync(db, token))
                return new(409, Code: "RESERVATION_SCHEMA_UNSUPPORTED");
            if (!await db.Set<RequisitionItem>().AsNoTracking().AnyAsync(row => row.Id == itemId, token))
                return new(404);

            var rows = from row in db.Set<StockReservation>().AsNoTracking()
                       join warehouse in db.Warehouses.AsNoTracking() on row.WarehouseId equals warehouse.Id
                       where row.RequisitionItemId == itemId
                       orderby row.CreatedAt descending, row.Id descending
                       select new ReservationHistoryLine(row.Id, row.RequisitionItemId,
                           new ShortageReference(warehouse.Id, warehouse.Code, warehouse.Name), row.Quantity,
                           row.ConsumedQuantity, row.ReleasedQuantity, row.Quantity - row.ConsumedQuantity - row.ReleasedQuantity,
                           row.CreatedAt, EF.Property<byte[]>(row, "RowVersion"));
            var result = await ReadPageAsync(rows, page, size, token);
            await transaction.CommitAsync(token);
            return new(200, result);
        }, token);

    private async Task<bool> CanReadAsync(Guid actor, CancellationToken token) =>
        (await permissions.GetScopesAsync(actor, RequisitionPermissions.Consolidate, token)).Contains(PermissionScope.All);

    private static async Task<AdministrationPage<T>> ReadPageAsync<T>(IQueryable<T> query, int page, int size, CancellationToken token)
    {
        var count = await query.CountAsync(token);
        var offset = (long)(page - 1) * size;
        var rows = offset < count ? await query.Skip((int)offset).Take(size).ToArrayAsync(token) : [];
        return new(rows, page, size, count);
    }
}
