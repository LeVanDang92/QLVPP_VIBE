using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Categories;

public interface ICategoryStore
{
    Task<AdministrationPage<CategoryData>> ListAsync(CategoryQuery request, CancellationToken token);
    Task<CategoryData?> FindAsync(Guid id, CancellationToken token);
    Task<CategoryResult> CreateAsync(CategoryChange change, CancellationToken token);
    Task<CategoryResult> UpdateAsync(CategoryChange change, CancellationToken token);
    Task<CategoryResult> DeactivateAsync(CategoryChange change, CancellationToken token);
}
