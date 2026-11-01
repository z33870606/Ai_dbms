using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Records;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController]
[Route("api/tables/{tableId:guid}/views")]
public sealed class ViewsController(SavedViewManagement views) : ControllerBase
{
    [HttpGet, Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> List(Guid tableId, CancellationToken token) => Ok(await views.ListAsync(tableId, token));
    [HttpPost, Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Create(Guid tableId, SaveViewRequest request, CancellationToken token) =>
        Ok(await views.SaveAsync(tableId, null, request, token));
    [HttpPut("{id:guid}"), Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Update(Guid tableId, Guid id, SaveViewRequest request, CancellationToken token) =>
        Ok(await views.SaveAsync(tableId, id, request, token));
    [HttpDelete("{id:guid}"), Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Delete(Guid tableId, Guid id, [FromQuery] int expectedVersion, CancellationToken token)
    {
        await views.DeleteAsync(tableId, id, expectedVersion, token);
        return NoContent();
    }
}
