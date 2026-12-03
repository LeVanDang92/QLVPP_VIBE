namespace OfficeSupply.Api.Security;

internal static class MutationHeaders
{
    internal static bool TryReadVersion(string header, out byte[] version)
    {
        version = new byte[8];
        return header.Length == 14 && header[0] == '"' && header[^1] == '"' &&
            Convert.TryFromBase64String(header[1..^1], version, out var length) && length == version.Length &&
            Convert.ToBase64String(version) == header[1..^1];
    }

    internal static bool TryReadKey(string header, out Guid key) =>
        Guid.TryParseExact(header, "D", out key) && key != Guid.Empty;
}
