namespace OfficeSupply.Application.Features.Inventory;

public sealed record ReleaseStockReservation(Guid Actor, string CorrelationId, Guid Key,
    Guid ReservationId, byte[] Version, string Reason);
