using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Warehouses;

public interface IWarehouseStore
{
    Task<AdministrationPage<WarehouseData>> ListAsync(WarehouseQuery query, WarehouseScope scope, CancellationToken token);
    Task<WarehouseData?> FindAsync(Guid id, WarehouseScope scope, CancellationToken token);
    Task<WarehouseResult> CreateAsync(WarehouseChange change, CancellationToken token);
    Task<WarehouseResult> UpdateAsync(WarehouseChange change, CancellationToken token);
    Task<WarehouseResult> DeactivateAsync(WarehouseChange change, CancellationToken token);
}
