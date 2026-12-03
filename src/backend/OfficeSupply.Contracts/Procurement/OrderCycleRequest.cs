using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public sealed record OrderCycleRequest([Required, StringLength(7)] string Code, [Required, StringLength(33)] string DeadlineAt);
