using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.OrderCycles;

public interface IOrderCycleStore
{
    Task<AdministrationPage<OrderCycleData>> ListAsync(OrderCycleQuery query, CancellationToken token);
    Task<OrderCycleData?> FindAsync(Guid id, CancellationToken token);
    Task<OrderCycleResult> WriteAsync(OrderCycleChange change, CancellationToken token);
}
