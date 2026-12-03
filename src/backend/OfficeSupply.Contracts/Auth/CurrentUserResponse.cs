namespace OfficeSupply.Contracts.Auth;

public sealed record CurrentUserResponse(
    Guid UserId, string DisplayName, Guid? DepartmentId, IReadOnlyList<string> Roles,
    IReadOnlyList<PermissionGrantResponse> Permissions, bool MustChangePassword);
