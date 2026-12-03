using System.Globalization;
using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Domain.Suppliers;

public sealed record QuotationDraft(Guid SupplierId, DateOnly ValidUntil, string? Currency, string? Notes,
    IReadOnlyList<QuotationLine> Lines)
{
    public const string DefaultCurrency = "VND";
    public const decimal MaximumUnitPrice = 999999999999999.9999m;

    public static bool IsValidUnitPrice(decimal value) =>
        value > 0 && value <= MaximumUnitPrice && decimal.Round(value, 4) == value;

    public static bool TryParseUnitPrice(string? input, out decimal price)
    {
        price = 0;
        if (input is not { Length: > 0 and <= 20 }) return false;
        var point = input.IndexOf('.');
        var integer = point < 0 ? input.AsSpan() : input.AsSpan(0, point);
        var fraction = point < 0 ? ReadOnlySpan<char>.Empty : input.AsSpan(point + 1);
        return integer.Length is >= 1 and <= 15 && integer.IndexOfAnyExceptInRange('0', '9') < 0 &&
            (point < 0 || fraction.Length is >= 1 and <= 4 && fraction.IndexOfAnyExceptInRange('0', '9') < 0) &&
            decimal.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out price) &&
            IsValidUnitPrice(price);
    }

    public QuotationDraft Normalize()
    {
        var currency = Currency?.Trim().ToUpperInvariant() ?? DefaultCurrency;
        var notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
        if (SupplierId == Guid.Empty || currency != DefaultCurrency || notes?.Length > 1000 ||
            Lines.Any(line => line.ProductId == Guid.Empty || !RequisitionQuantity.IsValid(line.Quantity) ||
                !IsValidUnitPrice(line.UnitPrice)) || Lines.Select(line => line.ProductId).Distinct().Count() != Lines.Count)
        {
            throw new ArgumentException("Invalid quotation draft fields or duplicate products.");
        }

        return this with { Currency = currency, Notes = notes };
    }
}
