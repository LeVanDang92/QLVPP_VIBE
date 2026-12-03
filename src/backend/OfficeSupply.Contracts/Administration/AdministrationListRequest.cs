using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed class AdministrationListRequest
{
    [Range(1, 1000000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [StringLength(100)]
    public string? Search { get; init; }

    [RegularExpression("^-?name$")]
    public string Sort { get; init; } = "name";
}
