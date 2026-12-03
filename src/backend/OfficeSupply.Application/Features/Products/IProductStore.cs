using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Application.Features.Products;

public interface IProductStore
{
    Task<AdministrationPage<ProductData>> ListAsync(ProductQuery request, CancellationToken token);
    Task<ProductData?> FindAsync(Guid id, CancellationToken token);
    Task<ProductResult> CreateAsync(ProductChange change, ProductValues values, CancellationToken token);
    Task<ProductResult> UpdateAsync(ProductChange change, ProductValues values, CancellationToken token);
    Task<ProductResult> DeactivateAsync(ProductChange change, CancellationToken token);
}
