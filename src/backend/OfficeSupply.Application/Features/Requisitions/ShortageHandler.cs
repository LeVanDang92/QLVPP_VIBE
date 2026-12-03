namespace OfficeSupply.Application.Features.Requisitions;

public sealed class ShortageHandler(IShortageQueries queries)
{
    public Task<ShortageResult> ListAsync(Guid actor, ShortageQuery query, CancellationToken token)
    {
        if (query.CycleId == Guid.Empty || query.DepartmentId == Guid.Empty ||
            query.ProductId == Guid.Empty || query.RequisitionId == Guid.Empty)
            return Task.FromResult(new ShortageResult(400, Code: "VALIDATION_FAILED"));

        return queries.ListAsync(actor, query, token);
    }

    public Task<Administration.AdministrationPage<ShortageReference>?> OptionsAsync(Guid actor, string kind,
        string? search, int page, int size, CancellationToken token) =>
        queries.OptionsAsync(actor, kind, search?.Trim(), page, size, token);

    public Task<ReservationHistoryResult> ReservationsAsync(Guid actor, Guid itemId, int page, int size, CancellationToken token) =>
        itemId == Guid.Empty ? Task.FromResult(new ReservationHistoryResult(404)) : queries.ReservationsAsync(actor, itemId, page, size, token);
}
