namespace OfficeSupply.Application.Features.Administration;

public sealed class AdministrationItem
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Code { get; init; }
    public string? Details { get; init; }
    public bool? IsActive { get; init; }
}
