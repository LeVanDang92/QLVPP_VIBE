using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Catalog;

public sealed record ProductRequest(
    [Required, StringLength(50)] string Code,
    [Required, StringLength(200)] string Name,
    Guid CategoryId,
    Guid UnitOfMeasureId,
    [StringLength(1000)] string? Description,
    [Required, StringLength(64)] string MinimumStockLevel);
