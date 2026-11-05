using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Dashboards;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

// 所有成員都能看儀表板與計算結果（資料讀取權限本來就涵蓋整個工作區）；只有管理者能新增、修改、刪除。
[ApiController]
[Route("api/dashboards")]
public sealed class DashboardsController(DashboardManagement dashboards) : ControllerBase
{
    [HttpGet, Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> List(CancellationToken token) => Ok(await dashboards.ListAsync(token));

    [HttpGet("{id:guid}"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> Get(Guid id, CancellationToken token) => Ok(await dashboards.GetAsync(id, token));

    [HttpPost, Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Create(SaveDashboardRequest request, CancellationToken token) =>
        Ok(await dashboards.SaveAsync(null, request, token));

    [HttpPut("{id:guid}"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Update(Guid id, SaveDashboardRequest request, CancellationToken token) =>
        Ok(await dashboards.SaveAsync(id, request, token));

    [HttpDelete("{id:guid}"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] int expectedVersion, CancellationToken token)
    {
        await dashboards.DeleteAsync(id, expectedVersion, token);
        return NoContent();
    }

    [HttpPost("data"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> Data(DashboardDataRequest request, CancellationToken token) =>
        Ok(await dashboards.ComputeAsync(request, token));
}
