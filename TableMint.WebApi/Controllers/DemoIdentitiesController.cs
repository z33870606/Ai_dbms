using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.JobRoles;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

/// <summary>
/// 驗證環境（5090，免登入）的示範身分：一鍵切成老闆、業務、倉管，看到的是真實權限（沿用 X-Test-User）。
/// 只有開了 Authentication:BypassAuth（限 Development／Testing）才有；正式環境（登入模式）一律 404。
/// 老闆＝沒帶 X-Test-User 的預設身分（建立工作區的管理者）；業務、倉管是這個工作區的可編輯成員，
/// 職務依名稱對到「出貨」「倉管」（例如套用進銷存範本後就有），沒有就只有權限等級。
/// </summary>
[ApiController]
[Route("api/demo/identities")]
public sealed class DemoIdentitiesController(
    VerifyMode verify,
    CurrentWorkspaceContext workspace,
    IWorkspaceMembership membership,
    IJobRoleRepository jobRoles,
    JobRoleManagement jobRoleManagement) : ControllerBase
{
    public sealed record DemoIdentity(string Key, string Label, string? UserId, string Role, string? JobRole);
    public sealed record DemoIdentityView(string Key, string Label, string? UserId, bool Ready);

    public static readonly IReadOnlyList<DemoIdentity> Identities =
    [
        new("boss", "老闆（管理者）", null, WorkspaceRoles.Admin, null),
        new("sales", "業務（可編輯、出貨）", "demo-sales", WorkspaceRoles.Editor, "出貨"),
        new("warehouse", "倉管（可編輯、倉管）", "demo-warehouse", WorkspaceRoles.Editor, "倉管"),
    ];

    /// <summary>目前工作區的示範身分，Ready＝已經是這個工作區的成員（可以直接切過去）。</summary>
    [HttpGet, Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> List(CancellationToken token)
    {
        RequireVerify();
        return Ok(await ViewsAsync(token));
    }

    /// <summary>管理者把業務、倉管加進目前工作區（已在就照示範設定補上權限等級與職務），回傳可切換的身分。</summary>
    [HttpPost, Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Ensure(CancellationToken token)
    {
        RequireVerify();
        var workspaceId = workspace.Access.WorkspaceId;
        var me = User.FindFirstValue("sub") ?? throw new ForbiddenException("forbidden", "Sign in first.");
        var members = (await membership.ListMembersAsync(workspaceId, token)).ToDictionary(m => m.UserId);
        var roles = await jobRoles.ListAsync(workspaceId, token);
        foreach (var identity in Identities.Where(i => i.UserId is not null))
        {
            var userId = identity.UserId!;
            var mine = await jobRoles.GetMemberRolesAsync(workspaceId, userId, token);
            if (!members.TryGetValue(userId, out var member))
            {
                var invitation = await membership.CreateInvitationAsync(workspaceId, identity.Role, me, token);
                await membership.AcceptInvitationAsync(invitation.Token, userId, identity.Label.Split('（')[0] + "（示範）", token);
            }
            else if (member.Role != identity.Role)
            {
                await membership.UpdateRoleAsync(workspaceId, userId, identity.Role, token);
            }
            // 補上示範職務（例如之後才套用範本），管理者另外指派的職務保留。
            var role = roles.FirstOrDefault(r => r.Name == identity.JobRole);
            if (role is not null && !mine.Contains(role.Id))
                await jobRoleManagement.SetMemberRolesAsync(workspaceId, userId, new SetMemberJobRolesRequest([.. mine, role.Id]), token);
        }
        return Ok(await ViewsAsync(token));
    }

    private async Task<IReadOnlyList<DemoIdentityView>> ViewsAsync(CancellationToken token)
    {
        var members = (await membership.ListMembersAsync(workspace.Access.WorkspaceId, token)).Select(m => m.UserId).ToHashSet();
        return Identities.Select(i => new DemoIdentityView(i.Key, i.Label, i.UserId, i.UserId is null || members.Contains(i.UserId))).ToArray();
    }

    private void RequireVerify()
    {
        if (!verify.DemoIdentities) throw new NotFoundException("not_found", "Not found.");
    }
}
