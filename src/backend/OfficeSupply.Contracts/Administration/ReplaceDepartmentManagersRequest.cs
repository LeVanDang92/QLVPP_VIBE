using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Administration;

public sealed record ReplaceDepartmentManagersRequest([Required, MaxLength(100)] Guid[] ManagerUserIds);
