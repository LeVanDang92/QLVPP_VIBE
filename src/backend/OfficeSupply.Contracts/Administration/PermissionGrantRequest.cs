using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record PermissionGrantRequest([Required, StringLength(100)] string Permission, [Required] string Scope);
