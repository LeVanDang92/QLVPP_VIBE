using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.Requisitions;

public static class DraftLines
{
    public static RequisitionLine[]? Canonicalize(IReadOnlyList<RequisitionLineInput?>? input)
    {
        if (input is null || input.Count == 0)
        {
            return null;
        }

        var parsed = new List<RequisitionLine>(input.Count);
        foreach (var item in input)
        {
            if (item is null || item.ProductId == Guid.Empty || !RequisitionQuantity.TryParse(item.Quantity, out var quantity) ||
                item.Reason is { Length: > 1000 })
            {
                return null;
            }

            parsed.Add(new(item.ProductId, Guid.Empty, quantity, NormalizeText(item.Reason)));
        }

        var result = new List<RequisitionLine>();
        foreach (var group in parsed.GroupBy(line => line.ProductId).OrderBy(group => group.Key))
        {
            var quantity = group.Sum(line => line.Quantity);
            var reason = string.Join('\n', group.Select(line => line.Reason).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
            if (!RequisitionQuantity.IsValid(quantity) || reason.Length > 1000)
            {
                return null;
            }

            result.Add(new(group.Key, Guid.Empty, quantity, reason.Length == 0 ? null : reason));
        }

        return result.ToArray();
    }

    internal static string? NormalizeText(string? value) => string.IsNullOrWhiteSpace(value) ? null :
        value.Trim().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
