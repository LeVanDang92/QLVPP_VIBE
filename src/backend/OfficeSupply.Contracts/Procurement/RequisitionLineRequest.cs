using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public sealed record RequisitionLineRequest(Guid ProductId, [Required, StringLength(19)] string Quantity, [StringLength(1000)] string? Reason);
