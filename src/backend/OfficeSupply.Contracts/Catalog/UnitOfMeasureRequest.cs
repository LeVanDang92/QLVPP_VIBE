using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Catalog;

public sealed record UnitOfMeasureRequest([Required, StringLength(50)] string Code, [Required, StringLength(200)] string Name);
