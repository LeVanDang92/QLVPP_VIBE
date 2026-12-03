namespace OfficeSupply.Contracts.Procurement;

public sealed record RequisitionItemResponse(Guid Id, Guid ProductId, string Quantity, string? Reason, string ProductCode,
    string ProductName, Guid UnitOfMeasureId, string UnitCode, string UnitName, bool CanChangeLine);
