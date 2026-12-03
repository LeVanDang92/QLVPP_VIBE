using OfficeSupply.Domain.Authorization;

namespace OfficeSupply.Application.Features.Administration;

public interface IPermissionReader
{
    Task<PermissionScope[]> GetScopesAsync(Guid userId, string permission, CancellationToken cancellationToken);
    Task<Guid?> GetActiveDepartmentAsync(Guid userId, CancellationToken cancellationToken);
}
