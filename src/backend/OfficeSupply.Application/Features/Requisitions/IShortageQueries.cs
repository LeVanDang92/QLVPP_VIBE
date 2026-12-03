using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Requisitions;

public interface IShortageQueries
{
    Task<ShortageResult> ListAsync(Guid actor, ShortageQuery query, CancellationToken token);
    Task<AdministrationPage<ShortageReference>?> OptionsAsync(Guid actor, string kind, string? search, int page, int size, CancellationToken token);
    Task<ReservationHistoryResult> ReservationsAsync(Guid actor, Guid itemId, int page, int size, CancellationToken token);
}
