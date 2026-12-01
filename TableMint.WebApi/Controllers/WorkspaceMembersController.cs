using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.JobRoles;
using TableMint.WebApi.Contracts;

namespace TableMint.WebApi.Controllers;

/// <summary>
/// 成員管理以路由上的 workspaceId 判斷權限，不依賴 X-Workspace-Id 標頭，
/// 避免「在 A 工作區是 admin」被拿來管理 B 工作區。
/// </summary>
[ApiController]
[Authorize]
public sealed class WorkspaceMembersController(
    IWorkspaceProvisioner workspaces,
    IWorkspaceMembership membership,
    IJobRoleRepository jobRoles,
    JobRoleManagement jobRoleManagement)
    : ControllerBase
{
    private const int TokenMaxLength = 200;

    [HttpGet("api/workspaces/{workspaceId:guid}/members")]
    [ProducesResponseType<IReadOnlyList<WorkspaceMemberView>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WorkspaceMemberView>>> List(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: false, cancellationToken);
        var members = await membership.ListMembersAsync(workspaceId, cancellationToken);
        var roles = await jobRoles.ListMemberRolesAsync(workspaceId, cancellationToken);
        return Ok(members.Select(member => ToView(member, roles.GetValueOrDefault(member.UserId))).ToArray());
    }

    /// <summary>指派職務（整組取代）。職務決定看得到哪些頁面，與權限等級分開。</summary>
    [HttpPut("api/workspaces/{workspaceId:guid}/members/{userId}/job-roles")]
    [ProducesResponseType<WorkspaceMemberView>(StatusCodes.Status200OK)]
    public async Task<ActionResult<WorkspaceMemberView>> SetJobRoles(
        Guid workspaceId,
        string userId,
        SetMemberJobRolesRequest request,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: true, cancellationToken);
        var ids = await jobRoleManagement.SetMemberRolesAsync(workspaceId, userId, request, cancellationToken);
        var member = (await membership.ListMembersAsync(workspaceId, cancellationToken)).Single(item => item.UserId == userId);
        return Ok(ToView(member, ids));
    }

    [HttpPost("api/workspaces/{workspaceId:guid}/invitations")]
    [ProducesResponseType<InvitationView>(StatusCodes.Status201Created)]
    public async Task<ActionResult<InvitationView>> Invite(
        Guid workspaceId,
        CreateInvitationContract request,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: true, cancellationToken);
        var (note, roles) = await ValidateInvitationAsync(workspaceId, request.Note, request.JobRoleIds, cancellationToken);
        var invitation = await membership.CreateInvitationAsync(
            workspaceId,
            RequireRole(request.Role),
            UserId(),
            cancellationToken,
            note,
            roles);
        return StatusCode(StatusCodes.Status201Created, ToView(invitation));
    }

    /// <summary>重新產生：原來的連結作廢，用同樣的權限等級、備註與職務產生新的連結（例如對方說連結弄丟了）。</summary>
    [HttpPost("api/workspaces/{workspaceId:guid}/invitations/{invitationId:guid}/renew")]
    [ProducesResponseType<InvitationView>(StatusCodes.Status201Created)]
    public async Task<ActionResult<InvitationView>> RenewInvitation(
        Guid workspaceId,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: true, cancellationToken);
        var pending = (await membership.ListInvitationsAsync(workspaceId, cancellationToken)).SingleOrDefault(item => item.Id == invitationId)
            ?? throw new NotFoundException("invitation_not_found", "Invitation was not found.");
        var (note, roles) = await ValidateInvitationAsync(workspaceId, pending.Note, pending.JobRoleIds, cancellationToken, dropMissing: true);
        await membership.RevokeInvitationAsync(workspaceId, invitationId, cancellationToken);
        var invitation = await membership.CreateInvitationAsync(workspaceId, pending.Role, UserId(), cancellationToken, note, roles);
        return StatusCode(StatusCodes.Status201Created, ToView(invitation));
    }

    // 備註最多 60 字；職務必須是這個工作區的（重新產生時，之後被刪的職務直接略過）。
    private async Task<(string? Note, IReadOnlyList<Guid> Roles)> ValidateInvitationAsync(Guid workspaceId, string? note, IReadOnlyList<Guid>? jobRoleIds,
        CancellationToken cancellationToken, bool dropMissing = false)
    {
        var text = note?.Trim();
        if (text?.Length > 60) throw new RequestValidationException("invalid_invitation", "An invitation note can have at most 60 characters.");
        var known = (await jobRoles.ListAsync(workspaceId, cancellationToken)).Select(role => role.Id).ToHashSet();
        var ids = (jobRoleIds ?? []).Distinct().ToArray();
        if (!dropMissing && ids.Any(id => !known.Contains(id))) throw new NotFoundException("job_role_not_found", "Job role was not found.");
        return (string.IsNullOrEmpty(text) ? null : text, ids.Where(known.Contains).ToArray());
    }

    private static InvitationView ToView(WorkspaceInvitation invitation) =>
        new(invitation.Id, invitation.WorkspaceId, invitation.Role, invitation.ExpiresAt, invitation.Token, invitation.Note, invitation.JobRoleIds ?? []);

    [HttpGet("api/workspaces/{workspaceId:guid}/invitations")]
    [ProducesResponseType<IReadOnlyList<PendingInvitation>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PendingInvitation>>> ListInvitations(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: true, cancellationToken);
        return Ok(await membership.ListInvitationsAsync(workspaceId, cancellationToken));
    }

    [HttpDelete("api/workspaces/{workspaceId:guid}/invitations/{invitationId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeInvitation(
        Guid workspaceId,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: true, cancellationToken);
        await membership.RevokeInvitationAsync(workspaceId, invitationId, cancellationToken);
        return NoContent();
    }

    [HttpPut("api/workspaces/{workspaceId:guid}/members/{userId}")]
    [ProducesResponseType<WorkspaceMemberView>(StatusCodes.Status200OK)]
    public async Task<ActionResult<WorkspaceMemberView>> UpdateRole(
        Guid workspaceId,
        string userId,
        UpdateMemberRoleContract request,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: true, cancellationToken);
        var member = await membership.UpdateRoleAsync(
            workspaceId,
            userId,
            RequireRole(request.Role),
            cancellationToken);
        return Ok(ToView(member, await jobRoles.GetMemberRolesAsync(workspaceId, userId, cancellationToken)));
    }

    [HttpDelete("api/workspaces/{workspaceId:guid}/members/{userId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Remove(
        Guid workspaceId,
        string userId,
        CancellationToken cancellationToken)
    {
        // 任何成員都可以自己離開；移除別人需要 admin。
        var leavingSelf = string.Equals(userId, UserId(), StringComparison.Ordinal);
        await RequireAccessAsync(workspaceId, adminOnly: !leavingSelf, cancellationToken);
        await membership.RemoveMemberAsync(workspaceId, userId, cancellationToken);
        return NoContent();
    }

    [HttpPut("api/workspaces/{workspaceId:guid}/members/me/display-name")]
    [ProducesResponseType<WorkspaceMemberView>(StatusCodes.Status200OK)]
    public async Task<ActionResult<WorkspaceMemberView>> FillDisplayName(
        Guid workspaceId,
        FillDisplayNameContract request,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: false, cancellationToken);
        var member = await membership.FillDisplayNameIfEmptyAsync(
            workspaceId,
            UserId(),
            request.DisplayName,
            cancellationToken);
        return Ok(ToView(member, await jobRoles.GetMemberRolesAsync(workspaceId, UserId(), cancellationToken)));
    }

    [HttpPost("api/invitations/accept")]
    [ProducesResponseType<WorkspaceView>(StatusCodes.Status200OK)]
    public async Task<ActionResult<WorkspaceView>> Accept(
        AcceptInvitationContract request,
        CancellationToken cancellationToken)
    {
        var token = request.Token?.Trim();
        if (string.IsNullOrEmpty(token) || token.Length > TokenMaxLength)
        {
            throw new RequestValidationException(
                "invitation_token_required",
                "A valid invitation token is required.");
        }

        var access = await membership.AcceptInvitationAsync(
            token,
            UserId(),
            User.FindFirstValue("name") ?? User.FindFirstValue("email"),
            cancellationToken);
        var named = await workspaces.GetAccessAsync(
            UserId(),
            access.WorkspaceId,
            cancellationToken) ?? access;
        return Ok(new WorkspaceView(named.WorkspaceId, named.WorkspaceName, named.Role, named.IsPersonal));
    }

    private async Task RequireAccessAsync(
        Guid workspaceId,
        bool adminOnly,
        CancellationToken cancellationToken)
    {
        var access = await workspaces.GetAccessAsync(UserId(), workspaceId, cancellationToken);
        // 非成員一律回 404，不透露這個 Workspace 是否存在。
        if (access is null)
        {
            throw new NotFoundException("workspace_not_found", "Workspace was not found.");
        }

        if (adminOnly && access.Role != WorkspaceRoles.Admin)
        {
            throw new ForbiddenException(
                "admin_required",
                "Only Workspace admins can manage members.");
        }
    }

    private static string RequireRole(string? role)
    {
        var normalized = role?.Trim().ToLowerInvariant();
        if (!WorkspaceRoles.IsValid(normalized))
        {
            throw new RequestValidationException(
                "invalid_role",
                $"Role must be one of: {string.Join(", ", WorkspaceRoles.All)}.");
        }

        return normalized!;
    }

    private string UserId() => User.FindFirstValue("sub")
        ?? throw new InvalidOperationException(
            "The authenticated token does not contain a subject claim.");

    private static WorkspaceMemberView ToView(WorkspaceMember member, IReadOnlyList<Guid>? jobRoleIds) =>
        new(member.UserId, member.DisplayName, member.Role, member.JoinedAt, jobRoleIds ?? []);
}

public sealed record WorkspaceMemberView(
    string UserId,
    string? DisplayName,
    string Role,
    DateTimeOffset JoinedAt,
    IReadOnlyList<Guid> JobRoleIds);

public sealed record InvitationView(
    Guid Id,
    Guid WorkspaceId,
    string Role,
    DateTimeOffset ExpiresAt,
    string Token,
    string? Note = null,
    IReadOnlyList<Guid>? JobRoleIds = null);
