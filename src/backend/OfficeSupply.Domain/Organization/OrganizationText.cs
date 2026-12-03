namespace OfficeSupply.Domain.Organization;

internal static class OrganizationText
{
    internal static string Required(string value, int maximumLength, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var trimmed = value.Trim();
        if (trimmed.Length > maximumLength)
        {
            throw new ArgumentException("The value exceeds its maximum length.", parameterName);
        }

        return trimmed;
    }

    internal static string Code(string code)
    {
        return Required(code, 50, nameof(code)).ToUpperInvariant();
    }
}
