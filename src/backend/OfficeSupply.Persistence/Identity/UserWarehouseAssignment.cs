namespace OfficeSupply.Persistence.Identity;

internal sealed class UserWarehouseAssignment(Guid userId, Guid warehouseId)
{
    public Guid UserId { get; private set; } = userId;
    public Guid WarehouseId { get; private set; } = warehouseId;
}
