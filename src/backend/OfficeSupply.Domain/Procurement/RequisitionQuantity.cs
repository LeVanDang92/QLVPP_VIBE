using System.Globalization;

namespace OfficeSupply.Domain.Procurement;

public static class RequisitionQuantity
{
    public const decimal Maximum = 999999999999999.999m;

    public static bool IsValid(decimal quantity) => quantity > 0 && quantity <= Maximum && decimal.Round(quantity, 3) == quantity;

    public static bool TryParse(string? value, out decimal quantity)
    {
        quantity = 0;
        if (value is not { Length: > 0 and <= 19 })
        {
            return false;
        }

        var point = value.IndexOf('.');
        var integral = point < 0 ? value.AsSpan() : value.AsSpan(0, point);
        var fraction = point < 0 ? ReadOnlySpan<char>.Empty : value.AsSpan(point + 1);
        return integral.Length is >= 1 and <= 15 && integral.IndexOfAnyExceptInRange('0', '9') < 0 &&
            (point < 0 || fraction.Length is >= 1 and <= 3 && fraction.IndexOfAnyExceptInRange('0', '9') < 0) &&
            decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out quantity) && IsValid(quantity);
    }
}
