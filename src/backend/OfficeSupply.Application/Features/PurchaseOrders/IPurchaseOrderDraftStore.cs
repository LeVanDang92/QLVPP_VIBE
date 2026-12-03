namespace OfficeSupply.Application.Features.PurchaseOrders;

public interface IPurchaseOrderDraftStore
{
    Task<PurchaseOrderResult> ListAsync(Guid actor, PurchaseOrderQuery query, CancellationToken token);
    Task<PurchaseOrderResult> FindAsync(Guid actor, Guid id, CancellationToken token);
    Task<VendorOrderExport.Result> ReadVendorOrderAsync(Guid actor, Guid id, CancellationToken token);
    Task<PurchaseOrderResult> WriteAsync(PurchaseOrderChange command, CancellationToken token);
    Task<PurchaseOrderResult> ConfirmAsync(ConfirmPurchaseOrder command, CancellationToken token);
    Task<PurchaseOrderResult> CancelAsync(CancelPurchaseOrder command, CancellationToken token);
}
