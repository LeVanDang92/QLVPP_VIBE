namespace OfficeSupply.Contracts.Procurement;

public sealed record ShortagePageResponse(IReadOnlyList<ShortageLineResponse> Items, int Page, int PageSize, int TotalCount);

public sealed record ShortageLineResponse(Guid RequisitionItemId, Guid RequisitionId, string RequisitionNumber,
    Guid CycleId, string CycleCode, ShortageReferenceResponse Department, ShortageReferenceResponse Product,
    ShortageReferenceResponse UnitOfMeasure, string Requested, string Fulfilled, string Reserved, string OpenPurchase,
    string Shortage, IReadOnlyList<string> ReservationEligibilityIssues);

public sealed record ShortageReferenceResponse(Guid Id, string Code, string Name);
