using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Application.Features.Administration;

public sealed record AdministrationGrant(string Permission, PermissionScope Scope);
