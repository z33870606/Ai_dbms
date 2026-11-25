using System.Security.Claims;
using TableMint.Application.Abstractions;
using TableMint.Application.JobRoles;

namespace TableMint.WebApi.Runtime;

/// <summary>目前請求的人在這個工作區的身分：管理者看得到全部頁面；其他人依自己的職務。</summary>
public sealed class CurrentPageViewer(
    CurrentWorkspaceContext workspace,
    IHttpContextAccessor http,
    IJobRoleRepository roles) : IPageViewerContext
{
    private PageViewer? cached;

    public async Task<PageViewer> GetAsync(CancellationToken token)
    {
        if (cached is not null) return cached;
        var access = workspace.Access;
        if (access.Role == WorkspaceRoles.Admin) return cached = new PageViewer(true, [], true);
        var userId = http.HttpContext?.User.FindFirstValue("sub");
        Guid[] mine = userId is null ? [] : await roles.GetMemberRolesAsync(access.WorkspaceId, userId, token);
        var canOpen = (await roles.ListAsync(access.WorkspaceId, token)).Any(r => r.CanOpenTables && mine.Contains(r.Id));
        return cached = new PageViewer(false, mine, canOpen);
    }
}
