using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.Requisitions;

public sealed record ShortageLine(Guid RequisitionItemId, Guid RequisitionId, string RequisitionNumber,
    Guid CycleId, string CycleCode, ShortageReference Department, ShortageReference Product, ShortageReference UnitOfMeasure,
    decimal Requested, DemandCoverage Coverage, decimal Shortage, IReadOnlyList<string> ReservationEligibilityIssues);

public sealed record ShortageReference(Guid Id, string Code, string Name);
