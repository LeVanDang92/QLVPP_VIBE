namespace OfficeSupply.Application.Features.OrderCycles;

public sealed record OrderCycleResult(int Status, OrderCycleData? Data = null, string? Code = null);
