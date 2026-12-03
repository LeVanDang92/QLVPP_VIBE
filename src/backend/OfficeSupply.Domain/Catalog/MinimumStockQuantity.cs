using System.Globalization;

namespace OfficeSupply.Domain.Catalog;

public static class MinimumStockQuantity
{
    public const decimal Maximum = 999999999999999.999m;

    public static bool IsValid(decimal value) =>
        value >= 0 && value <= Maximum && ((decimal.GetBits(value)[3] >> 16) & 0xFF) <= 3;

    public static bool TryParse(string? input, out decimal quantity)
    {
        quantity = 0;
        if (string.IsNullOrEmpty(input) || input.Length > 64)
        {
            return false;
        }

        var separator = input.IndexOf('.');
        if (separator == 0 || (separator > 0 && input.Length - separator - 1 is < 1 or > 3))
        {
            return false;
        }

        for (var i = 0; i < input.Length; i++)
        {
            if (i != separator && !char.IsAsciiDigit(input[i]))
            {
                return false;
            }
        }

        return decimal.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out quantity) &&
            IsValid(quantity);
    }

    public static string Format(decimal value) => value.ToString("0.000", CultureInfo.InvariantCulture);
}
