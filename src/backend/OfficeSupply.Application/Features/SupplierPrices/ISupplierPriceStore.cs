namespace OfficeSupply.Application.Features.SupplierPrices;

public interface ISupplierPriceStore
{
    Task<SupplierPriceResult> CreateAsync(CreateSupplierPrice command, CancellationToken token);
    Task<SupplierPriceResult> ListAsync(Guid actorId, SupplierPriceQuery query, CancellationToken token);
    Task<SupplierPriceResult> FindEffectiveAsync(Guid actorId, SupplierPriceKey key, DateOnly asOf, CancellationToken token);
}
