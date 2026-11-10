using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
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
    IWorkspaceMembership membership)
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
        return Ok(members.Select(ToView).ToArray());
    }

    [HttpPost("api/workspaces/{workspaceId:guid}/invitations")]
    [ProducesResponseType<InvitationView>(StatusCodes.Status201Created)]
    public async Task<ActionResult<InvitationView>> Invite(
        Guid workspaceId,
        CreateInvitationContract request,
        CancellationToken cancellationToken)
    {
        await RequireAccessAsync(workspaceId, adminOnly: true, cancellationToken);
        var invitation = await membership.CreateInvitationAsync(
            workspaceId,
            RequireRole(request.Role),
            UserId(),
            cancellationToken);
        return StatusCode(
            StatusCodes.Status201Created,
            new InvitationView(
                invitation.Id,
                invitation.WorkspaceId,
                invitation.Role,
                invitation.ExpiresAt,
                invitation.Token));
    }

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
        return Ok(ToView(member));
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
        return Ok(ToView(member));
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
        return Ok(new WorkspaceView(named.WorkspaceId, named.WorkspaceName, named.Role));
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

    private static WorkspaceMemberView ToView(WorkspaceMember member) =>
        new(member.UserId, member.DisplayName, member.Role, member.JoinedAt);
}

public sealed record WorkspaceMemberView(
    string UserId,
    string? DisplayName,
    string Role,
    DateTimeOffset JoinedAt);

public sealed record InvitationView(
    Guid Id,
    Guid WorkspaceId,
    string Role,
    DateTimeOffset ExpiresAt,
    string Token);
