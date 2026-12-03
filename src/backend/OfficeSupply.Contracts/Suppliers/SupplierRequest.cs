using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Suppliers;

public sealed record SupplierRequest([Required, StringLength(50)] string Code, [Required, StringLength(200)] string Name,
    [StringLength(256)] string? Email = null, [StringLength(32)] string? Phone = null,
    [StringLength(1000)] string? Address = null);
