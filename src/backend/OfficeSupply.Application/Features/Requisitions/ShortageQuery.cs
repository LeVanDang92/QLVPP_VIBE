namespace OfficeSupply.Application.Features.Requisitions;

public sealed record ShortageQuery(Guid? CycleId, Guid? DepartmentId, Guid? ProductId, Guid? RequisitionId,
    string ShortageStatus, string Sort, int Page, int PageSize);
