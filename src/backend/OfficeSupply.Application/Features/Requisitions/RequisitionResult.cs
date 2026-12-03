namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionResult(int Status, RequisitionDetail? Data = null, string? Code = null, string? Detail = null);
