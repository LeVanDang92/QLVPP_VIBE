using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Contracts.Administration;

namespace OfficeSupply.Api.Controllers.Administration;

[ApiController]
[Authorize(Policy = AdministrationPermissions.Audit)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/audit-logs")]
public sealed class AuditAdministrationController(IAuditReader audit) : ControllerBase
{
    [HttpGet]
    public async Task<AuditLogPageResponse> List([FromQuery] AdministrationListRequest request, CancellationToken token)
    {
        var result = await audit.ReadAsync(request.Page, request.PageSize, request.ToQuery().Search, token);
        return new(result.Items.Select(log => new AuditLogResponse(log.Id, log.ActorId, log.Action, log.ResourceType,
            log.ResourceId, log.OccurredAt, log.CorrelationId, log.BeforeJson, log.AfterJson, log.Reason)).ToArray(),
            result.Page, result.PageSize, result.TotalCount);
    }
}
