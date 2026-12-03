namespace OfficeSupply.Contracts.Procurement;

public sealed record OrderCycleResponse(Guid Id, string Code, DateTimeOffset DeadlineAt, string Status,
    string? ReopenedReason, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string Version);
