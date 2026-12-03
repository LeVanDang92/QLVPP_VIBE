namespace OfficeSupply.Application.Features.Administration;

public interface IAuditReader
{
    Task<AdministrationPage<AdministrationAuditEntry>> ReadAsync(int page, int size, string? search, CancellationToken token);
}
