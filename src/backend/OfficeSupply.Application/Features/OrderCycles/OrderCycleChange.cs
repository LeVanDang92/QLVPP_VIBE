namespace OfficeSupply.Application.Features.OrderCycles;

public sealed record OrderCycleChange(OrderCycleAction Action, Guid ActorId, string CorrelationId, Guid? Id,
    Guid? Key, byte[]? Version, string? Code, DateTimeOffset? DeadlineAt, string? Reason);
