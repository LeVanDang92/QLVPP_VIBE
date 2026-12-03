namespace OfficeSupply.Domain.Procurement;

public enum PurchaseOrderStatus
{
    Draft,
    Confirmed,
    PartiallyReceived,
    Received,
    Closed,
    Cancelled
}
