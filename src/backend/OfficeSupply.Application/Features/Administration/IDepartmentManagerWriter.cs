namespace OfficeSupply.Application.Features.Administration;

public interface IDepartmentManagerWriter
{
    Task<ReplaceDepartmentManagersResult> ReplaceAsync(ReplaceDepartmentManagersCommand command, CancellationToken token);
}
