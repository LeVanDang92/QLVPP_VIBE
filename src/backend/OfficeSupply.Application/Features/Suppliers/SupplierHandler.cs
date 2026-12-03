using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Suppliers;

namespace OfficeSupply.Application.Features.Suppliers;

public sealed class SupplierHandler(ISupplierStore store)
{
    public Task<AdministrationPage<SupplierData>> ListAsync(SupplierQuery request, CancellationToken token) =>
        store.ListAsync(request, token);

    public async Task<SupplierResult> FindAsync(Guid id, CancellationToken token)
    {
        var supplier = await store.FindAsync(id, token);
        return supplier is null ? new(404) : new(200, supplier);
    }

    public Task<SupplierResult> CreateAsync(SupplierChange change, CancellationToken token) =>
        ValidateAsync(change, store.CreateAsync, token);

    public Task<SupplierResult> UpdateAsync(SupplierChange change, CancellationToken token) =>
        ValidateAsync(change, store.UpdateAsync, token);

    public Task<SupplierResult> DeactivateAsync(SupplierChange change, CancellationToken token) =>
        store.DeactivateAsync(change, token);

    private static Task<SupplierResult> ValidateAsync(SupplierChange change,
        Func<SupplierChange, CancellationToken, Task<SupplierResult>> execute, CancellationToken token)
    {
        try
        {
            if (change.Values is null)
            {
                return Task.FromResult(new SupplierResult(400, Code: "VALIDATION_FAILED"));
            }

            change = change with { Values = Supplier.Normalize(change.Values) };
        }
        catch (ArgumentException exception)
        {
            return Task.FromResult(new SupplierResult(400, Code: exception.ParamName == nameof(SupplierValues.Email)
                ? "INVALID_SUPPLIER_EMAIL" : "VALIDATION_FAILED"));
        }

        return execute(change, token);
    }
}
