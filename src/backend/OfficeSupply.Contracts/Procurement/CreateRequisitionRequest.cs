using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public sealed record CreateRequisitionRequest(Guid CycleId, Guid DepartmentId, [StringLength(1000)] string? Notes,
    [Required, MinLength(1)] RequisitionLineRequest?[] Items);
