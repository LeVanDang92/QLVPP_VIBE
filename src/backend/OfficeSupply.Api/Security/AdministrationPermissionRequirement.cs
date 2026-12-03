using Microsoft.AspNetCore.Authorization;
using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Api.Security;

internal sealed record AdministrationPermissionRequirement(string Permission, bool GlobalOnly,
    PermissionScope? ExactScope = null) : IAuthorizationRequirement;
