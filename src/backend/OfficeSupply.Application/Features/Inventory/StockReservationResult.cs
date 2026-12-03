namespace OfficeSupply.Application.Features.Inventory;

public sealed record StockReservationResult(int Status, StockReservationData? Data = null, string? Code = null);
