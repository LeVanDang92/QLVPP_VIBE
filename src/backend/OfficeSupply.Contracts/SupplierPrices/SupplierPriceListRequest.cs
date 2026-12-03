using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.SupplierPrices;

public sealed class SupplierPriceListRequest
{
    [Range(1, 1000000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    public Guid? SupplierId { get; init; }
    public Guid? ProductId { get; init; }
    public string? Currency { get; init; }
    public DateOnly? AsOf { get; init; }
}
