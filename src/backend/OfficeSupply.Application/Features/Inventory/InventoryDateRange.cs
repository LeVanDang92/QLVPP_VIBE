using System.Globalization;

namespace OfficeSupply.Application.Features.Inventory;

public static class InventoryDateRange
{
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public static bool TryResolve(string? from, string? to, out DateTimeOffset? start, out DateTimeOffset? end)
    {
        start = null;
        end = null;
        return TryBoundary(from, out start) && TryBoundary(to, out end) &&
            (!start.HasValue || !end.HasValue || start < end);
    }

    private static bool TryBoundary(string? value, out DateTimeOffset? utc)
    {
        utc = null;
        if (value is null)
        {
            return true;
        }

        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }

        var midnight = date.ToDateTime(TimeOnly.MinValue);
        if (Vietnam.IsInvalidTime(midnight))
        {
            return false;
        }

        utc = TimeZoneInfo.ConvertTimeToUtc(midnight, Vietnam);
        return true;
    }
}
