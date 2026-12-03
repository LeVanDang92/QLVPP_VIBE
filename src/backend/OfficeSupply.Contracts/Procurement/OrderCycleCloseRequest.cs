using System.ComponentModel.DataAnnotations;

namespace OfficeSupply.Contracts.Procurement;

public sealed record OrderCycleCloseRequest([StringLength(1000)] string? Reason);
