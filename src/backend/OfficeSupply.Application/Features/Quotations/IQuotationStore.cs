using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Quotations;

public interface IQuotationStore
{
    Task<AdministrationPage<QuotationSummary>?> ListAsync(Guid actorId, QuotationQuery query, CancellationToken token);
    Task<QuotationResult> FindAsync(Guid actorId, Guid id, CancellationToken token);
    Task<QuotationResult> WriteAsync(QuotationChange change, CancellationToken token);
    Task<QuotationResult> ChangeStateAsync(ChangeQuotationState change, CancellationToken token);
}
