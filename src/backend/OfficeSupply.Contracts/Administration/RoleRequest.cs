using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record RoleRequest([Required, StringLength(256)] string Name);
