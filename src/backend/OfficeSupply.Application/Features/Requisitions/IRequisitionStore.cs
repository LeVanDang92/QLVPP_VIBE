using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Application.Features.Requisitions;

public interface IRequisitionStore
{
    Task<AdministrationPage<RequisitionData>> ListAsync(RequisitionReadScope scope, RequisitionQuery query, CancellationToken token);
    Task<RequisitionDetail?> FindAsync(RequisitionReadScope scope, Guid id, CancellationToken token);
    Task<RequisitionResult> WriteAsync(RequisitionChange change, CancellationToken token);
    Task<RequisitionResult> ChangeSubmissionAsync(RequisitionOwnerAction action, CancellationToken token);
    Task<RequisitionResult> DecideAsync(RequisitionDecision decision, CancellationToken token);
}
