namespace OfficeSupply.Application.Features.Administration;

public interface IAdministrationWriter
{
    Task<AdministrationResult> ExecuteAsync(AdministrationChange change, CancellationToken token);
}
