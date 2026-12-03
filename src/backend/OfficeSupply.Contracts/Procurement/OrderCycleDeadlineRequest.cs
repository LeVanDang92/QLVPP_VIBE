using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public sealed record OrderCycleDeadlineRequest([Required, StringLength(33)] string DeadlineAt, [Required, StringLength(1000)] string Reason);
