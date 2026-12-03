namespace OfficeSupply.Application.Features.Suppliers;

public sealed record SupplierQuery(int Page, int PageSize, string Sort, string? Search, bool? IsActive);
