using System.Globalization;
using System.Text;
using OfficeSupply.Domain.Procurement;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.PurchaseOrders;

public static class VendorOrderCsv
{
    public const string ContentType = "text/csv; charset=utf-8";
    public const int MaxBytes = 5 * 1024 * 1024;
    private static readonly UTF8Encoding Encoding = new(true, true);
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    private const string Header = "PONumber,SupplierCode,SupplierName,OrderDate,ExpectedDate,ProductCode,ProductName,Unit,Quantity,UnitPrice,Currency,LineAmount,OrderTotal";

    public static (byte[]? Content, string? Code) Create(VendorOrderExport order, CancellationToken token)
    {
        if (order.Lines.Count > VendorOrderExport.MaxRows) return (null, "PO_EXPORT_LIMIT_EXCEEDED");
        if (order.Lines.Count == 0 || order.Currency != PurchaseOrderMoney.Currency ||
            order.Lines.Any(line => !RequisitionQuantity.IsValid(line.Quantity) || !QuotationDraft.IsValidUnitPrice(line.UnitPrice)))
            return (null, "PO_EXPORT_DATA_INCONSISTENT");

        decimal[] amounts;
        decimal total;
        try
        {
            amounts = order.Lines.Select(line => PurchaseOrderMoney.LineAmount(line.Quantity, line.UnitPrice)).ToArray();
            total = amounts.Sum();
            if (total > QuotationDraft.MaximumUnitPrice) return (null, "PO_EXPORT_DATA_INCONSISTENT");
        }
        catch (OverflowException)
        {
            return (null, "PO_EXPORT_DATA_INCONSISTENT");
        }

        var header = string.Join(',', Cell(order.Number), Cell(order.SupplierCode), Cell(order.SupplierName),
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(order.OrderedAt, Vietnam).DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            order.ExpectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty);
        using var file = new MemoryStream();
        file.Write(Encoding.GetPreamble());
        WriteRow(file, Header);
        for (var index = 0; index < order.Lines.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var line = order.Lines[index];
            var row = string.Join(',', header, Cell(line.ProductCode), Cell(line.ProductName), Cell(line.UnitCode),
                Decimal(line.Quantity, "F3"), Decimal(line.UnitPrice, "F4"), order.Currency,
                Decimal(amounts[index], "F4"), Decimal(total, "F4"));
            if (!WriteRow(file, row)) return (null, "PO_EXPORT_LIMIT_EXCEEDED");
        }
        return (file.ToArray(), null);
    }

    public static string FileName(string number) => number.Length is >= 4 and <= 30 &&
        number.StartsWith("PO-", StringComparison.Ordinal) &&
        number.All(value => char.IsAsciiLetterUpper(value) || char.IsAsciiDigit(value) || value == '-')
        ? number + ".csv" : "purchase-order.csv";

    private static string Decimal(decimal value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    private static bool WriteRow(MemoryStream file, string row)
    {
        if (file.Length + Encoding.GetByteCount(row) + 2 > MaxBytes) return false;
        file.Write(Encoding.GetBytes(row));
        file.Write("\r\n"u8);
        return true;
    }

    private static string Cell(string value)
    {
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.Value is '=' or '+' or '-' or '@' || Rune.IsControl(rune) ||
                Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format)
            {
                value = "'" + value;
                break;
            }
            if (!Rune.IsWhiteSpace(rune)) break;
        }
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
