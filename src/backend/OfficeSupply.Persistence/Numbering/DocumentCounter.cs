namespace OfficeSupply.Persistence.Numbering;

internal sealed class DocumentCounter
{
    public required string DocumentType { get; init; }
    public required string Period { get; init; }
    public long LastNumber { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public Guid? UpdatedBy { get; init; }
    public byte[] RowVersion { get; init; } = [];
}
