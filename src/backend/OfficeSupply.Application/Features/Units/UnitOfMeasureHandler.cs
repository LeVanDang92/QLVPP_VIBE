using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Application.Features.Units;

public sealed class UnitOfMeasureHandler(IUnitOfMeasureStore store)
{
    public Task<AdministrationPage<UnitOfMeasureData>> ListAsync(UnitOfMeasureQuery request, CancellationToken token) =>
        store.ListAsync(request, token);

    public async Task<UnitOfMeasureResult> FindAsync(Guid id, CancellationToken token)
    {
        var unit = await store.FindAsync(id, token);
        return unit is null ? new(404) : new(200, unit);
    }

    public Task<UnitOfMeasureResult> CreateAsync(UnitOfMeasureChange change, CancellationToken token) =>
        ValidateAsync(change, store.CreateAsync, token);

    public Task<UnitOfMeasureResult> UpdateAsync(UnitOfMeasureChange change, CancellationToken token) =>
        ValidateAsync(change, store.UpdateAsync, token);

    public Task<UnitOfMeasureResult> DeactivateAsync(UnitOfMeasureChange change, CancellationToken token) =>
        store.DeactivateAsync(change, token);

    private static Task<UnitOfMeasureResult> ValidateAsync(UnitOfMeasureChange change,
        Func<UnitOfMeasureChange, CancellationToken, Task<UnitOfMeasureResult>> execute, CancellationToken token)
    {
        try
        {
            change = change with
            {
                Code = UnitOfMeasure.NormalizeCode(change.Code ?? ""),
                Name = UnitOfMeasure.NormalizeName(change.Name ?? "")
            };
        }
        catch (ArgumentException)
        {
            return Task.FromResult(new UnitOfMeasureResult(400, Code: "VALIDATION_FAILED"));
        }

        return execute(change, token);
    }
}
