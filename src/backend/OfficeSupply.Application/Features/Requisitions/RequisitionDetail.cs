namespace OfficeSupply.Application.Features.Requisitions;

public sealed record RequisitionDetail(RequisitionData Header, string? Notes, IReadOnlyList<RequisitionItemData> Items,
    IReadOnlyList<ApprovalHistoryEntry>? ApprovalHistory = null);
