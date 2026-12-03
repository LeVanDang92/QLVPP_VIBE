using System.Text.Json.Serialization;

namespace OfficeSupply.Application.Features.Administration;

public sealed record AdministrationChange(Guid ActorId, string CorrelationId, string Operation,
    Guid? Id = null, byte[]? Version = null, Guid? IdempotencyKey = null, string? Name = null,
    string? Code = null, string? Email = null, string? InitialPassword = null, Guid? DepartmentId = null,
    Guid? EmployeeId = null, Guid[]? RoleIds = null, AdministrationGrant[]? Grants = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid[]? WarehouseIds = null);
