namespace OfficeSupply.Domain.Procurement;

public sealed record RequisitionLine(Guid ProductId, Guid UnitOfMeasureId, decimal Quantity, string? Reason);
