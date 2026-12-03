using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Suppliers;

public interface ISupplierStore
{
    Task<AdministrationPage<SupplierData>> ListAsync(SupplierQuery request, CancellationToken token);
    Task<SupplierData?> FindAsync(Guid id, CancellationToken token);
    Task<SupplierResult> CreateAsync(SupplierChange change, CancellationToken token);
    Task<SupplierResult> UpdateAsync(SupplierChange change, CancellationToken token);
    Task<SupplierResult> DeactivateAsync(SupplierChange change, CancellationToken token);
}
