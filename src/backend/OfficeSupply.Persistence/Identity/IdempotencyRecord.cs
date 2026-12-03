namespace OfficeSupply.Persistence.Identity;

internal sealed class IdempotencyRecord
{
    public Guid UserId { get; init; }
    public required string Operation { get; init; }
    public required string Key { get; init; }
    public required byte[] RequestHash { get; init; }
    public byte[]? ProtectedPasswordFingerprint { get; init; }
    public int StatusCode { get; init; }
    public string? ResponseJson { get; init; }
    public Guid? ResourceId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}
