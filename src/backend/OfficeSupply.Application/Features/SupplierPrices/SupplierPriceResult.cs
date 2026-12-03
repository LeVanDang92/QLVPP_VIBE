using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.SupplierPrices;

public sealed record SupplierPriceResult(int Status, SupplierPriceData? Data = null,
    AdministrationPage<SupplierPriceData>? Page = null, string? Code = null);
