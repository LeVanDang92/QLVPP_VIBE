namespace OfficeSupply.Contracts.Procurement;

public sealed record RequisitionResponse(Guid Id, string Number, Guid CycleId, Guid DepartmentId, Guid RequestedBy,
    string Status, Guid? AssignedApproverId, DateTimeOffset? SubmittedAt, DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt, string Version, string CycleCode, string DepartmentCode, string DepartmentName,
    string? Notes, IReadOnlyList<RequisitionItemResponse> Items, IReadOnlyList<ApprovalHistoryResponse> ApprovalHistory)
    : RequisitionSummaryResponse(Id, Number, CycleId, DepartmentId, RequestedBy, Status, AssignedApproverId, SubmittedAt,
        CreatedAt, UpdatedAt, Version, CycleCode, DepartmentCode, DepartmentName);
