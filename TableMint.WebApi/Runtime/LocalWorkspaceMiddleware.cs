using System.Security.Claims;
using TableMint.Application.Abstractions;

namespace TableMint.WebApi.Runtime;

/// <summary>
/// 關閉登入（Authgear:Enabled=false）時的工作區：所有請求共用 DefaultTenantId。
/// 沒有身分的請求是管理者（本機展示）；開了 Authentication:BypassAuth 時，X-Test-User 若是這個工作區的成員，
/// 就用他的權限等級與職務，方便在免登入的驗證環境切換身分。
/// </summary>
public sealed class LocalWorkspaceMiddleware(RequestDelegate next)
{
    public const string WorkspaceName = "本機工作區";

    public async Task InvokeAsync(
        HttpContext httpContext,
        ITenantContext tenant,
        IWorkspaceProvisioner workspaces,
        CurrentWorkspaceContext currentWorkspace)
    {
        if (httpContext.Request.Path.StartsWithSegments("/api"))
        {
            var userId = httpContext.User.FindFirstValue("sub");
            var access = userId is null
                ? null
                : await workspaces.GetAccessAsync(userId, tenant.TenantId, httpContext.RequestAborted);
            currentWorkspace.Initialize(access ?? new WorkspaceAccess(tenant.TenantId, WorkspaceName, WorkspaceRoles.Admin));
        }

        await next(httpContext);
    }
}
