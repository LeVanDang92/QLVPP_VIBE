using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.OrderCycles;

public sealed record OrderCycleData(Guid Id, string Code, DateTimeOffset DeadlineAt, OrderCycleStatus Status,
    string? ReopenedReason, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string Version);
