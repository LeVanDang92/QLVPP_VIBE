namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed class PurchaseOrderHandler(IPurchaseOrderDraftStore store)
{
    public Task<PurchaseOrderResult> ListAsync(Guid actor, PurchaseOrderQuery query, CancellationToken token) =>
        store.ListAsync(actor, query, token);

    public Task<PurchaseOrderResult> FindAsync(Guid actor, Guid id, CancellationToken token) =>
        store.FindAsync(actor, id, token);

    public Task<VendorOrderExport.Result> ReadVendorOrderAsync(Guid actor, Guid id, CancellationToken token) =>
        store.ReadVendorOrderAsync(actor, id, token);

    public Task<PurchaseOrderResult> ConfirmAsync(ConfirmPurchaseOrder command, CancellationToken token) =>
        store.ConfirmAsync(command, token);

    public Task<PurchaseOrderResult> CancelAsync(CancelPurchaseOrder command, CancellationToken token)
    {
        var reason = command.Reason.Trim();
        return reason.Length is 0 or > 1000 ? Task.FromResult(new PurchaseOrderResult(400, "VALIDATION_FAILED"))
            : store.CancelAsync(command with { Reason = reason }, token);
    }

    public Task<PurchaseOrderResult> WriteAsync(PurchaseOrderChange command, CancellationToken token)
    {
        var draft = command.Draft.Normalize();
        return draft is null ? Task.FromResult(new PurchaseOrderResult(400, "VALIDATION_FAILED"))
            : store.WriteAsync(command with { Draft = draft }, token);
    }
}
