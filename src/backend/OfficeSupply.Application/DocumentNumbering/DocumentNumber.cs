using System.Globalization;

namespace OfficeSupply.Application.DocumentNumbering;

public static class DocumentNumber
{
    public static DateOnly PeriodFromOrderCycleCode(string cycleCode)
    {
        if (cycleCode is not { Length: 7 } || !DateOnly.TryParseExact(cycleCode + "-01", "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var period))
        {
            throw new ArgumentException("The order cycle code must be a valid YYYY-MM value.", nameof(cycleCode));
        }

        return period;
    }

    public static string Prefix(DocumentType documentType) => documentType switch
    {
        DocumentType.Requisition => "REQ",
        DocumentType.Quotation => "QTN",
        DocumentType.PurchaseOrder => "PO",
        _ => throw new ArgumentOutOfRangeException(nameof(documentType), documentType, "Unsupported document type.")
    };

    public static string PeriodKey(DateOnly period) => period.ToString("yyyyMM", CultureInfo.InvariantCulture);

    public static string Format(DocumentType documentType, DateOnly period, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        return FormattableString.Invariant($"{Prefix(documentType)}-{PeriodKey(period)}-{sequence:D6}");
    }
}
