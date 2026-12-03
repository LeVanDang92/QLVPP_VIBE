using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.PurchaseOrders;

// The caller owns the scoped transaction and saves all staged changes together.
public interface IPurchaseOrderStore
{
    Task<(PurchaseOrder Order, byte[] Version)?> LoadAsync(Guid id, CancellationToken token);

    PurchaseOrder StageDraft(string number, PurchaseOrderDraft draft, DateTimeOffset now, Guid? actor);

    void StageDraftItems(PurchaseOrder order, byte[] expectedVersion, IReadOnlyList<PurchaseOrderLine> lines,
        DateTimeOffset now, Guid? actor);

    Task<PurchaseOrderReferenceError?> CheckDraftReferencesAsync(PurchaseOrderDraft draft, CancellationToken token);
}
