using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record ReplaceUserRolesRequest([Required, MaxLength(100)] Guid[] RoleIds);
