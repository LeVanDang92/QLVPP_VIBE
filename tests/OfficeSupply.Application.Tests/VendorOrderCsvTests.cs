using System.Text;
using OfficeSupply.Application.Features.PurchaseOrders;

namespace OfficeSupply.Application.Tests;

public sealed class VendorOrderCsvTests
{
    [Theory]
    [InlineData("=SUM(1,2)")]
    [InlineData(" +1")]
    [InlineData("-1")]
    [InlineData(" @cmd")]
    [InlineData("\tvalue")]
    [InlineData("\r\nvalue")]
    [InlineData("\u00a0\u200b=value")]
    public void Create_NeutralizesSpreadsheetPrefixesBeforeEscaping(string value)
    {
        var order = Document([Line() with { ProductName = value }]);
        var result = VendorOrderCsv.Create(order, CancellationToken.None);
        var bytes = Assert.IsType<byte[]>(result.Content);
        Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, bytes[..3]);
        Assert.Contains("\"'" + value + "\"", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Create_PreservesExactDecimalTextAndRoundsLinesBeforeSumming()
    {
        var order = Document([Line(), Line() with { ProductCode = "SKU-2", Quantity = 999_999_999_999_999.999m, UnitPrice = 0.0001m }]);
        var result = VendorOrderCsv.Create(order, CancellationToken.None);
        var csv = Encoding.UTF8.GetString(Assert.IsType<byte[]>(result.Content));
        Assert.Contains("2042-01-01,2042-02-02", csv);
        Assert.Contains("\"Mặt hàng \"\"X\"\", kế\r\ntiếp\"", csv);
        Assert.Contains("1.500,1.0000,VND,2.0000,100000000002.0000", csv);
        Assert.Contains("999999999999999.999,0.0001,VND,100000000000.0000,100000000002.0000", csv);
    }

    [Fact]
    public void Create_ReturnsNoPartialFileWhenTheRowOrByteLimitIsExceeded()
    {
        var rowLimit = VendorOrderCsv.Create(Document(Enumerable.Repeat(Line(), VendorOrderExport.MaxRows + 1).ToArray()), CancellationToken.None);
        var byteLimit = VendorOrderCsv.Create(Document(Enumerable.Repeat(Line() with { ProductName = new string('ế', 400) }, 5_000).ToArray()), CancellationToken.None);
        Assert.Equal((null, "PO_EXPORT_LIMIT_EXCEEDED"), rowLimit);
        Assert.Equal((null, "PO_EXPORT_LIMIT_EXCEEDED"), byteLimit);
    }

    [Theory]
    [InlineData("PO-204201-000001", "PO-204201-000001.csv")]
    [InlineData("../private", "purchase-order.csv")]
    [InlineData("PO-12\r\nContent-Disposition:", "purchase-order.csv")]
    public void FileName_AllowsOnlyASafePurchaseOrderIdentifier(string number, string expected) =>
        Assert.Equal(expected, VendorOrderCsv.FileName(number));

    private static VendorOrderExport Document(IReadOnlyList<VendorOrderExport.Line> lines) =>
        new("PO-204201-000001", "SUP-1", "Nhà cung cấp", new(2041, 12, 31, 18, 0, 0, TimeSpan.Zero), new(2042, 2, 2), "VND", lines);

    private static VendorOrderExport.Line Line() => new("SKU-1", "Mặt hàng \"X\", kế\r\ntiếp", "PCS", 1.500m, 1.0000m);
}
