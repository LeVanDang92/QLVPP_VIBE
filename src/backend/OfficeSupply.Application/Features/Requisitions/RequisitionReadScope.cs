namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionReadScope(bool All, Guid? OwnerId, Guid? DepartmentId);
