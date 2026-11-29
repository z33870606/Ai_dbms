using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Dashboards;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

// 頁面（原儀表板）。成員只列得到、讀得到給自己職務的頁面（DashboardManagement 檢查，直接開網址回 403）；
// 只有管理者能新增、修改、刪除，以及計算還沒保存的區塊（編輯時的預覽）。
// 注意：頁面權限只決定看得到哪些頁面，還不是資料安全；成員仍可經資料表 API 讀取工作區資料。
[ApiController]
[Route("api/dashboards")]
public sealed class DashboardsController(DashboardManagement dashboards) : ControllerBase
{
    [HttpGet, Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> List([FromQuery] Guid? asRole, CancellationToken token) => Ok(await dashboards.ListAsync(asRole, token));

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

    /// <summary>頁面順序（整個工作區共用）：送全部頁面 Id。</summary>
    [HttpPut("order"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Reorder(ReorderDashboardsRequest request, CancellationToken token) =>
        Ok(await dashboards.ReorderAsync(request, token));

    /// <summary>已保存頁面的數字卡與長條圖。</summary>
    [HttpPost("{id:guid}/data"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> PageData(Guid id, CancellationToken token) =>
        Ok(await dashboards.ComputePageAsync(id, token));

    /// <summary>頁面上的清單區塊：篩選、排序、分頁在後端，可帶「跟著的清單」選的那筆。</summary>
    [HttpPost("{id:guid}/widgets/{widgetId:guid}/records"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> ListRecords(Guid id, Guid widgetId, ListBlockRequest request, CancellationToken token) =>
        Ok(await dashboards.QueryListAsync(id, widgetId, request, token));

    /// <summary>唯讀摘要上的按鈕（例如「標為已出貨」）：照保存的設定改那一筆，需要可編輯資料的權限。</summary>
    [HttpPost("{id:guid}/widgets/{widgetId:guid}/actions/{actionId:guid}"), Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> RunAction(Guid id, Guid widgetId, Guid actionId, RunBlockActionRequest request, CancellationToken token) =>
        Ok(await dashboards.RunActionAsync(id, widgetId, actionId, request, token));

    /// <summary>編輯中的區塊預覽（還沒保存）。</summary>

    [HttpPost("data"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Data(DashboardDataRequest request, CancellationToken token) =>
        Ok(await dashboards.ComputeAsync(request, token));
}
