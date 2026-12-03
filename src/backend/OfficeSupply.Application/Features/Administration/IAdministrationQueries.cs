namespace OfficeSupply.Application.Features.Administration;

public interface IAdministrationQueries
{
    Task<AdministrationPage<AdministrationItem>> GetUsersAsync(AdministrationQuery query, CancellationToken token);
    Task<AdministrationPage<AdministrationItem>> GetRolesAsync(AdministrationQuery query, CancellationToken token);
    Task<AdministrationPage<AdministrationItem>> GetPermissionsAsync(AdministrationQuery query, CancellationToken token);
    Task<(int Status, AdministrationPage<WarehouseAssignmentData>? Page)> GetWarehouseOptionsAsync(Guid actor, Guid target,
        AdministrationQuery query, CancellationToken token);
    Task<AdministrationPage<AdministrationItem>> GetDepartmentsAsync(AdministrationQuery query, OrganizationAccess access, CancellationToken token);
    Task<AdministrationPage<AdministrationItem>> GetEmployeesAsync(AdministrationQuery query, OrganizationAccess access, CancellationToken token);
    Task<DepartmentManagers?> GetDepartmentManagersAsync(Guid id, OrganizationAccess access, CancellationToken token);
    Task<AdministrationPage<AdministrationItem>> GetManagerCandidatesAsync(Guid id, OrganizationAccess access,
        AdministrationQuery query, CancellationToken token);
}
