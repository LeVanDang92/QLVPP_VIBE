using OfficeSupply.Domain.Inventory;

namespace OfficeSupply.Application.Features.Inventory;

public sealed record StockBalanceLookup(bool ReferencesExist, StockBalance? Balance);
