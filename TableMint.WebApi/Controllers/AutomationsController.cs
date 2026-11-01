using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Records;
using TableMint.WebApi.Runtime;
namespace TableMint.WebApi.Controllers;
[ApiController, Route("api/tables/{tableId:guid}/automations")]
public sealed class AutomationsController(AutomationManagement rules) : ControllerBase
{
    [HttpGet, Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> List(Guid tableId, CancellationToken token) => Ok(await rules.ListAsync(tableId, token));
    [HttpGet("logs"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> Logs(Guid tableId, CancellationToken token) => Ok(await rules.LogsAsync(tableId, token));
    [HttpPost, Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Create(Guid tableId, SaveAutomationRequest request, CancellationToken token) => Ok(await rules.SaveAsync(tableId, null, request, token));
    [HttpPut("{id:guid}"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Update(Guid tableId, Guid id, SaveAutomationRequest request, CancellationToken token) => Ok(await rules.SaveAsync(tableId, id, request, token));
}
