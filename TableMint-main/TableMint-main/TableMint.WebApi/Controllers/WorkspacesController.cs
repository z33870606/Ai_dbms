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

        var workspace = await workspaces.CreateAsync(
            UserId(),
            request.Name,
            cancellationToken);
        return StatusCode(StatusCodes.Status201Created, ToView(workspace));
    }

    private string UserId() => User.FindFirstValue("sub")
        ?? throw new InvalidOperationException(
            "The authenticated token does not contain a subject claim.");

    private static WorkspaceView ToView(WorkspaceAccess access) =>
        new(access.WorkspaceId, access.WorkspaceName, access.Role);
}

public sealed record WorkspaceView(Guid Id, string Name, string Role);
