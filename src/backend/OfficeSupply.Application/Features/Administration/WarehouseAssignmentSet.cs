namespace OfficeSupply.Application.Features.Administration;

public static class WarehouseAssignmentSet
{
    public static Guid[]? Canonicalize(Guid[]? warehouses) =>
        warehouses is null || warehouses.Contains(Guid.Empty) || warehouses.Distinct().Count() != warehouses.Length
            ? null
            : warehouses.Order().ToArray();
}
