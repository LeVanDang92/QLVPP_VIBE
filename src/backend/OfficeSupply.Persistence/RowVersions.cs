namespace OfficeSupply.Persistence;

internal static class RowVersions
{
    internal static bool Matches<TEntity>(OfficeSupplyDbContext context, TEntity entity, byte[]? expected)
        where TEntity : class =>
        expected is not null && context.Entry(entity).Property<byte[]>("RowVersion").CurrentValue is { } current &&
        current.AsSpan().SequenceEqual(expected);

    internal static string Encode<TEntity>(OfficeSupplyDbContext context, TEntity entity) where TEntity : class =>
        Convert.ToBase64String(context.Entry(entity).Property<byte[]>("RowVersion").CurrentValue ??
            throw new InvalidOperationException("SQL Server did not return the resource version."));
}
