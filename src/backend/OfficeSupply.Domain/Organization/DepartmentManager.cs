namespace OfficeSupply.Domain.Organization;

public sealed class DepartmentManager
{
    private DepartmentManager()
    {
    }

    public DepartmentManager(Guid departmentId, Guid userId)
    {
        if (departmentId == Guid.Empty)
        {
            throw new ArgumentException("A department ID is required.", nameof(departmentId));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("A user ID is required.", nameof(userId));
        }

        DepartmentId = departmentId;
        UserId = userId;
    }

    public Guid DepartmentId { get; private set; }
    public Guid UserId { get; private set; }
}
