namespace OfficeSupply.Application.Features.Suppliers;

public sealed record SupplierResult(int Status, SupplierData? Data = null, string? Code = null);
