namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionItemData(Guid Id, Guid ProductId, decimal Quantity, string? Reason, string ProductCode,
    string ProductName, Guid UnitOfMeasureId, string UnitCode, string UnitName, bool CanChangeLine);
