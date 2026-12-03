namespace OfficeSupply.Application.Features.Requisitions;

public sealed class RequisitionHandler(IRequisitionStore store)
{
    public Task<RequisitionResult> DecideAsync(RequisitionDecision decision, CancellationToken token)
    {
        var reason = DraftLines.NormalizeText(decision.Reason);
        if (reason is { Length: > 1000 } || (reason is null && decision.Decision != ApprovalDecision.Approve))
            return Task.FromResult(new RequisitionResult(400, Code: "VALIDATION_FAILED",
                Detail: "Reject and return require a reason. Decision reasons must be at most 1000 characters."));

        return store.DecideAsync(decision with { Reason = reason }, token);
    }

    public Task<RequisitionResult> ChangeSubmissionAsync(RequisitionOwnerAction action, CancellationToken token)
    {
        var reason = DraftLines.NormalizeText(action.Reason);
        if (reason is { Length: > 1000 } || (action.Operation == RequisitionOwnerOperation.Cancel && reason is null))
        {
            return Task.FromResult(new RequisitionResult(400, Code: "VALIDATION_FAILED",
                Detail: reason is null ? "Cancellation requires a reason." : "The reason must be at most 1000 characters."));
        }

        return store.ChangeSubmissionAsync(action with { Reason = reason }, token);
    }

    public Task<RequisitionResult> ExecuteAsync(Guid actor, string correlationId, Guid? id, Guid? cycleId, Guid? departmentId,
        Guid? key, byte[]? version, string? notes, IReadOnlyList<RequisitionLineInput?>? items, CancellationToken token)
    {
        if (id is null && (cycleId is null || cycleId == Guid.Empty || departmentId is null || departmentId == Guid.Empty) ||
            notes is { Length: > 1000 } || DraftLines.Canonicalize(items) is not { } lines)
        {
            return Task.FromResult(new RequisitionResult(400, Code: "VALIDATION_FAILED",
                Detail: "Provide a valid cycle and department when creating, at least one item, positive quantities and valid notes and reasons."));
        }

        return store.WriteAsync(new(actor, correlationId, id, cycleId, departmentId, key, version,
            DraftLines.NormalizeText(notes), lines), token);
    }
}
