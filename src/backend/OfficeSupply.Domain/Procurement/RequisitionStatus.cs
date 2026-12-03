namespace OfficeSupply.Domain.Procurement;

public enum RequisitionStatus
{
    Draft,
    PendingApproval,
    Approved,
    Rejected,
    Returned,
    Cancelled,
    PartiallyFulfilled,
    Fulfilled
}
