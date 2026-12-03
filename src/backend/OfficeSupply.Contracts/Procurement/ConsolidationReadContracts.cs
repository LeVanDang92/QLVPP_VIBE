using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public class ConsolidationPageRequest
{
    [Range(1, 1000000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;
}

public sealed class ShortageOptionsRequest : ConsolidationPageRequest
{
    [Required, RegularExpression("^(cycle|department|product)$")]
    public string? Kind { get; init; }

    [StringLength(100)]
    public string? Search { get; init; }
}

public sealed record ConsolidationPageResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record ReservationHistoryLineResponse(Guid Id, Guid RequisitionItemId, ShortageReferenceResponse Warehouse,
    string Quantity, string ConsumedQuantity, string ReleasedQuantity, string ActiveHeld,
    DateTimeOffset CreatedAt, string Version);
