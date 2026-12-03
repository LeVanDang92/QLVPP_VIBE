namespace OfficeSupply.Application.Features.PurchaseOrders;

public sealed record VendorOrderExport(string Number, string SupplierCode, string SupplierName,
    DateTimeOffset OrderedAt, DateOnly? ExpectedDate, string Currency, IReadOnlyList<VendorOrderExport.Line> Lines)
{
    public const int MaxRows = 10_000;

    public sealed record Line(string ProductCode, string ProductName, string UnitCode, decimal Quantity, decimal UnitPrice);

    public sealed record Result(int Status, string? Code = null, VendorOrderExport? Order = null);
}
