using System.Globalization;

namespace OfficeSupply.Application.Features.OrderCycles;

public static class OrderCycleDeadline
{
    private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"];

    public static bool TryParseUtc(string? value, out DateTimeOffset deadline)
    {
        if (value is not null && (value.EndsWith('Z') || value.EndsWith("+00:00", StringComparison.Ordinal)) &&
            DateTimeOffset.TryParseExact(value, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out deadline))
        {
            return true;
        }

        deadline = default;
        return false;
    }
}
