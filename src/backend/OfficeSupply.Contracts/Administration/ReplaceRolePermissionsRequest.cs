using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record ReplaceRolePermissionsRequest(
    [Required, MaxLength(500)] PermissionGrantRequest[] Grants);
