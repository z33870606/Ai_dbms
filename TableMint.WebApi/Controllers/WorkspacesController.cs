using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.WebApi.Contracts;

namespace TableMint.WebApi.Controllers;

[ApiController]
[Authorize]
[Route("api/workspaces")]
public sealed class WorkspacesController(IWorkspaceProvisioner workspaces)
    : ControllerBase
{
    private const int WorkspaceNameMaxLength = 200;

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<WorkspaceView>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WorkspaceView>>> List(
        CancellationToken cancellationToken)
    {
        var items = await workspaces.ListAsync(UserId(), cancellationToken);
        return Ok(items.Select(ToView).ToArray());
    }

    [HttpPost]
    [ProducesResponseType<WorkspaceView>(StatusCodes.Status201Created)]
    public async Task<ActionResult<WorkspaceView>> Create(
        CreateWorkspaceContract request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new RequestValidationException(
                "workspace_name_required",
                "Workspace name is required.");
        }

        // 須與 workspaces.Name 欄位長度一致。
        if (request.Name.Trim().Length > WorkspaceNameMaxLength)
        {
            throw new RequestValidationException(
                "workspace_name_too_long",
                $"Workspace name must contain at most {WorkspaceNameMaxLength} characters.");
        }

        var workspace = await workspaces.CreateAsync(
            UserId(),
            request.Name,
            cancellationToken);
        return StatusCode(StatusCodes.Status201Created, ToView(workspace));
    }

    /// <summary>刪除（可還原）。只有這個工作區的管理者可以，個人工作區不能刪除。</summary>
    [HttpDelete("{workspaceId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid workspaceId, CancellationToken cancellationToken)
    {
        await workspaces.DeleteAsync(UserId(), workspaceId, cancellationToken);
        return NoContent();
    }

    /// <summary>自己是管理者、已刪除的工作區。</summary>
    [HttpGet("deleted")]
    [ProducesResponseType<IReadOnlyList<DeletedWorkspace>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<DeletedWorkspace>>> ListDeleted(
        CancellationToken cancellationToken) =>
        Ok(await workspaces.ListDeletedAsync(UserId(), cancellationToken));

    [HttpPost("{workspaceId:guid}/restore")]
    [ProducesResponseType<WorkspaceView>(StatusCodes.Status200OK)]
    public async Task<ActionResult<WorkspaceView>> Restore(Guid workspaceId, CancellationToken cancellationToken) =>
        Ok(ToView(await workspaces.RestoreAsync(UserId(), workspaceId, cancellationToken)));

    /// <summary>永久刪除已刪除的工作區，Name 要與工作區名稱相同。</summary>
    [HttpPost("{workspaceId:guid}/purge")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Purge(
        Guid workspaceId,
        PurgeWorkspaceRequest request,
        CancellationToken cancellationToken)
    {
        await workspaces.PurgeAsync(UserId(), workspaceId, request.Name ?? "", cancellationToken);
        return NoContent();
    }

    private string UserId() => User.FindFirstValue("sub")
        ?? throw new InvalidOperationException(
            "The authenticated token does not contain a subject claim.");

    private static WorkspaceView ToView(WorkspaceAccess access) =>
        new(access.WorkspaceId, access.WorkspaceName, access.Role, access.IsPersonal);
}

public sealed record WorkspaceView(Guid Id, string Name, string Role, bool IsPersonal);

public sealed record PurgeWorkspaceRequest(string? Name);
