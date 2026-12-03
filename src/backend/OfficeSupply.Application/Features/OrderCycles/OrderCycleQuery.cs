using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.OrderCycles;

public sealed record OrderCycleQuery(int Page, int PageSize, string? Search, string Sort, OrderCycleStatus? Status);
