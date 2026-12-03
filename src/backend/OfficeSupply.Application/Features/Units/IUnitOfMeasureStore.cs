using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Units;

public interface IUnitOfMeasureStore
{
    Task<AdministrationPage<UnitOfMeasureData>> ListAsync(UnitOfMeasureQuery request, CancellationToken token);
    Task<UnitOfMeasureData?> FindAsync(Guid id, CancellationToken token);
    Task<UnitOfMeasureResult> CreateAsync(UnitOfMeasureChange change, CancellationToken token);
    Task<UnitOfMeasureResult> UpdateAsync(UnitOfMeasureChange change, CancellationToken token);
    Task<UnitOfMeasureResult> DeactivateAsync(UnitOfMeasureChange change, CancellationToken token);
}
