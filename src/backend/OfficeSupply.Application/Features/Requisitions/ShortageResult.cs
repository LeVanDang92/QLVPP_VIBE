using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Requisitions;

public sealed record ShortageResult(int Status, AdministrationPage<ShortageLine>? Page = null, string? Code = null);
