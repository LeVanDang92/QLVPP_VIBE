namespace OfficeSupply.Contracts.Administration;

public sealed record AuditLogPageResponse(AuditLogResponse[] Items, int Page, int PageSize, int TotalCount);
