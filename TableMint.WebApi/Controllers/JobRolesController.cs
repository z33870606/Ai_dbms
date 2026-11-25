using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.JobRoles;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

// 職務清單所有成員都能讀（頁面設定、成員面板顯示名稱）；新增、修改、刪除限管理者。
[ApiController]
[Route("api/job-roles")]
public sealed class JobRolesController(JobRoleManagement roles) : ControllerBase
{
    [HttpGet, Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> List(CancellationToken token) => Ok(await roles.ListAsync(token));

    [HttpPost, Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Create(SaveJobRoleRequest request, CancellationToken token) =>
        Ok(await roles.SaveAsync(null, request, token));

    [HttpPut("{id:guid}"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Update(Guid id, SaveJobRoleRequest request, CancellationToken token) =>
        Ok(await roles.SaveAsync(id, request, token));

    [HttpDelete("{id:guid}"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] int expectedVersion, CancellationToken token)
    {
        await roles.DeleteAsync(id, expectedVersion, token);
        return NoContent();
    }
}
