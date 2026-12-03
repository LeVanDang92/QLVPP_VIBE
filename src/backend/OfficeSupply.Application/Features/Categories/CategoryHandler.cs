using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Application.Features.Categories;

public sealed class CategoryHandler(ICategoryStore store)
{
    public Task<AdministrationPage<CategoryData>> ListAsync(CategoryQuery request, CancellationToken token) =>
        store.ListAsync(request, token);

    public async Task<CategoryResult> FindAsync(Guid id, CancellationToken token)
    {
        var category = await store.FindAsync(id, token);
        return category is null ? new(404) : new(200, category);
    }

    public Task<CategoryResult> CreateAsync(CategoryChange change, CancellationToken token) =>
        ValidateAsync(change, store.CreateAsync, token);

    public Task<CategoryResult> UpdateAsync(CategoryChange change, CancellationToken token) =>
        ValidateAsync(change, store.UpdateAsync, token);

    public Task<CategoryResult> DeactivateAsync(CategoryChange change, CancellationToken token) =>
        store.DeactivateAsync(change, token);

    private static Task<CategoryResult> ValidateAsync(CategoryChange change,
        Func<CategoryChange, CancellationToken, Task<CategoryResult>> execute, CancellationToken token)
    {
        try
        {
            change = change with
            {
                Code = Category.NormalizeCode(change.Code ?? ""),
                Name = Category.NormalizeName(change.Name ?? "")
            };
        }
        catch (ArgumentException)
        {
            return Task.FromResult(new CategoryResult(400, Code: "VALIDATION_FAILED"));
        }

        return execute(change, token);
    }
}
