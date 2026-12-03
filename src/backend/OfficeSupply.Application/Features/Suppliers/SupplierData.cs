namespace OfficeSupply.Application.Features.Suppliers;

public sealed record SupplierData(Guid Id, string Code, string Name, string? Email, string? Phone, string? Address,
    bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, string Version);
