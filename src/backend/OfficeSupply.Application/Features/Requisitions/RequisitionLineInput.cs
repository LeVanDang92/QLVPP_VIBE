namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionLineInput(Guid ProductId, string? Quantity, string? Reason);
