namespace OfficeSupply.Contracts.Procurement;

public record RequisitionSummaryResponse(Guid Id, string Number, Guid CycleId, Guid DepartmentId, Guid RequestedBy,
    string Status, Guid? AssignedApproverId, DateTimeOffset? SubmittedAt, DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt, string Version, string CycleCode, string DepartmentCode, string DepartmentName);
