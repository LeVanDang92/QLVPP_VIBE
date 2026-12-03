namespace OfficeSupply.Application.Features.Units;

public sealed record UnitOfMeasureResult(int Status, UnitOfMeasureData? Data = null, string? Code = null);
