using System.Security.Claims;
using TableMint.Application.Abstractions;

namespace TableMint.WebApi.Runtime;

public sealed class WorkspaceResolutionMiddleware(RequestDelegate next)
{
    public const string WorkspaceHeader = "X-Workspace-Id";

    public async Task InvokeAsync(
        HttpContext httpContext,
        IWorkspaceProvisioner workspaces,
        CurrentWorkspaceContext currentWorkspace)
    {
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            var userId = httpContext.User.FindFirstValue("sub");
            if (string.IsNullOrWhiteSpace(userId))
            {
                throw new InvalidOperationException(
                    "The authenticated token does not contain a subject claim.");
            }

            var displayName = httpContext.User.FindFirstValue("name")
                ?? httpContext.User.FindFirstValue("email");
            var defaultAccess = await workspaces.EnsurePersonalWorkspaceAsync(
                userId,
                displayName,
                httpContext.RequestAborted);
            var access = defaultAccess;
            if (httpContext.Request.Headers.TryGetValue(
                    WorkspaceHeader,
                    out var requestedValue))
            {
                if (!Guid.TryParse(requestedValue, out var requestedId))
                {
                    await Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Invalid Workspace ID",
                        detail: $"{WorkspaceHeader} must contain a valid UUID.")
                        .ExecuteAsync(httpContext);
                    return;
                }

                access = await workspaces.GetAccessAsync(
                    userId,
                    requestedId,
                    httpContext.RequestAborted);
                if (access is null)
                {
                    await Results.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "Workspace access denied",
                        detail: "The authenticated user is not a member of this Workspace.")
                        .ExecuteAsync(httpContext);
                    return;
                }
            }

            currentWorkspace.Initialize(access);
        }

        await next(httpContext);
    }
}
