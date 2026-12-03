using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionQuery(int Page, int PageSize, string Sort, string? Search, Guid? CycleId,
    Guid? DepartmentId, RequisitionStatus? Status, Guid? Mine, Guid? AssignedTo = null);
