using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Requisitions;

public sealed record ReservationHistoryResult(int Status, AdministrationPage<ReservationHistoryLine>? Page = null, string? Code = null);

public sealed record ReservationHistoryLine(Guid Id, Guid RequisitionItemId, ShortageReference Warehouse,
    decimal Quantity, decimal ConsumedQuantity, decimal ReleasedQuantity, decimal ActiveHeld,
    DateTimeOffset CreatedAt, byte[] Version);
