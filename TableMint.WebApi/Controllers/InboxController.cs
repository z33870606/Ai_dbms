using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Inbox;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

// 收件匣：貼上訊息 → 提案 → 人確認後寫入帳本。看得到工作區的人都能看收件匣；
// 貼上、重新分析、試寫、確認、不處理要「可編輯」以上（和一般寫入資料相同），確認時勾「記住」順手存說法規則。
// 說法規則的整理（列出、刪除）屬於建置，和設定一樣只有管理者。
[ApiController]
[Route("api/inbox")]
public sealed class InboxController(InboxManagement inbox) : ControllerBase
{
    [HttpGet("settings"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> GetSettings(CancellationToken token) =>
        Ok(new { settings = await inbox.GetSettingsAsync(token) });

    [HttpPut("settings"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> SaveSettings(InboxSettings settings, CancellationToken token) =>
        Ok(await inbox.SaveSettingsAsync(settings, token));

    [HttpGet("items"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken token) =>
        Ok(await inbox.ListAsync(status != "all", token));

    [HttpGet("items/{id:guid}"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> Get(Guid id, CancellationToken token) => Ok(await inbox.GetAsync(id, token));

    [HttpPost("items"), Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Submit(SubmitInboxRequest request, CancellationToken token) =>
        Ok(await inbox.SubmitAsync(request, token));

    [HttpPost("items/{id:guid}/analyze"), Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Analyze(Guid id, AnalyzeInboxRequest request, CancellationToken token) =>
        Ok(await inbox.AnalyzeAsync(id, request, token));

    /// <summary>試寫：照人的選擇在交易裡寫一次、讀出影響後回復，不留下任何資料。</summary>
    [HttpPost("items/{id:guid}/preview"), Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Preview(Guid id, PreviewInboxRequest request, CancellationToken token) =>
        Ok(await inbox.PreviewAsync(id, request, token));

    [HttpPost("items/{id:guid}/confirm"), Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Confirm(Guid id, ConfirmInboxRequest request, CancellationToken token) =>
        Ok(await inbox.ConfirmAsync(id, request, token));

    [HttpPost("items/{id:guid}/dismiss"), Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<IActionResult> Dismiss(Guid id, DismissInboxRequest request, CancellationToken token) =>
        Ok(await inbox.DismissAsync(id, request, token));

    [HttpGet("rules"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Rules(CancellationToken token) => Ok(await inbox.ListRulesAsync(token));

    [HttpGet("rules/summary"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> RulesSummary(CancellationToken token) => Ok(await inbox.RulesSummaryAsync(token));

    [HttpDelete("rules/{id:guid}"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> DeleteRule(Guid id, CancellationToken token)
    {
        await inbox.DeleteRuleAsync(id, token);
        return NoContent();
    }
}
