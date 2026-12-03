using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Domain.Catalog;

namespace OfficeSupply.Application.Features.Products;

public sealed class ProductHandler(IProductStore store)
{
    public Task<AdministrationPage<ProductData>> ListAsync(ProductQuery request, CancellationToken token) =>
        store.ListAsync(request, token);

    public async Task<ProductResult> FindAsync(Guid id, CancellationToken token)
    {
        var product = await store.FindAsync(id, token);
        return product is null ? new(404) : new(200, product);
    }

    public Task<ProductResult> CreateAsync(ProductChange change, ProductInput input, CancellationToken token) =>
        SaveAsync(change, input, store.CreateAsync, token);

    public Task<ProductResult> UpdateAsync(ProductChange change, ProductInput input, CancellationToken token) =>
        SaveAsync(change, input, store.UpdateAsync, token);

    public Task<ProductResult> DeactivateAsync(ProductChange change, CancellationToken token) =>
        store.DeactivateAsync(change, token);

    private static Task<ProductResult> SaveAsync(ProductChange change, ProductInput input,
        Func<ProductChange, ProductValues, CancellationToken, Task<ProductResult>> write, CancellationToken token)
    {
        if (!MinimumStockQuantity.TryParse(input.MinimumStockLevel, out var quantity))
        {
            return Task.FromResult(new ProductResult(400, Code: "INVALID_MINIMUM_STOCK_LEVEL"));
        }

        ProductValues values;
        try
        {
            values = Product.Normalize(new(input.Code, input.Name, input.CategoryId, input.UnitOfMeasureId,
                input.Description, quantity));
        }
        catch (ArgumentException)
        {
            return Task.FromResult(new ProductResult(400, Code: "VALIDATION_FAILED"));
        }

        return write(change, values, token);
    }
}
