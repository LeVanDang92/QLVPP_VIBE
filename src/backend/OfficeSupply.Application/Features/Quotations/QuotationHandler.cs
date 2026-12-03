using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.Quotations;

public sealed class QuotationHandler(IQuotationStore store)
{
    public Task<AdministrationPage<QuotationSummary>?> ListAsync(Guid actorId, QuotationQuery query, CancellationToken token) =>
        store.ListAsync(actorId, query, token);

    public Task<QuotationResult> FindAsync(Guid actorId, Guid id, CancellationToken token) =>
        store.FindAsync(actorId, id, token);

    public Task<QuotationResult> ChangeStateAsync(ChangeQuotationState change, CancellationToken token)
    {
        var reason = string.IsNullOrWhiteSpace(change.Reason) ? null : change.Reason.Trim();
        if (reason?.Length > 1000 || reason is null && change.Action is (QuotationAction.Reject or QuotationAction.Cancel))
            return Task.FromResult(new QuotationResult(400, Code: "VALIDATION_FAILED"));
        return store.ChangeStateAsync(change with { Reason = reason }, token);
    }

    public Task<QuotationResult> WriteAsync(QuotationChange change, CancellationToken token)
    {
        try
        {
            return store.WriteAsync(change with { Draft = change.Draft.Normalize() }, token);
        }
        catch (ArgumentException)
        {
            return Task.FromResult(new QuotationResult(400, Code: "VALIDATION_FAILED"));
        }
    }
}
