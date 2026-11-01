using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Abstractions;
using TableMint.Application.Records;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController, Route("api/tables/{tableId:guid}/records/{recordId:guid}/approval")]
public sealed class ApprovalsController(IApprovalRepository approvals, ITenantContext tenant, IAuthorizationService authorization) : ControllerBase
{
    [HttpPost, Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Transition(Guid tableId, Guid recordId, ApprovalRequest request, CancellationToken token)
    {
        var canReview = (await authorization.AuthorizeAsync(User, null, AuthorizationPolicies.ManageSchema)).Succeeded;
        if (request.Action is "approve" or "reject" && !canReview) return Forbid();
        var actor = User.FindFirstValue("sub") ?? "local-demo-admin";
        return Ok(await approvals.TransitionAsync(tenant.TenantId, tableId, recordId, request, actor, canReview, token));
    }
}
