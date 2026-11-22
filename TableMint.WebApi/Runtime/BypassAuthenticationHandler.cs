using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace TableMint.WebApi.Runtime;

public sealed class BypassAuthenticationOptions : AuthenticationSchemeOptions
{
    public string UserId { get; set; } = BypassAuthenticationHandler.DefaultUserId;

    public string Role { get; set; } = "admin";

    public string WorkspaceId { get; set; } = "";
}

/// <summary>
/// 測試與本機開發用的驗證方案。不檢查 JWT，直接建立已登入的 ClaimsPrincipal。
/// 只在 Program 確認環境與 Authentication:BypassAuth 之後才會註冊。
/// </summary>
public sealed class BypassAuthenticationHandler(
    IOptionsMonitor<BypassAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<BypassAuthenticationOptions>(options, logger, encoder)
{
    public const string SchemeName = "Bypass";
    public const string DefaultUserId = "test-system-user";
    public const string UserHeader = "X-Test-User";
    public const string WorkspaceClaim = "workspace_id";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // 健康檢查、Swagger 與前端頁面不需要 Workspace，避免每個請求都去建測試使用者。
        if (!Request.Path.StartsWithSegments("/api"))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        // 瀏覽器無法替每個請求加標頭，所以也接受同名 Cookie（只在這個測試用方案裡）。
        var requestedUser = Request.Headers.TryGetValue(UserHeader, out var header) && !string.IsNullOrWhiteSpace(header)
            ? header.ToString()
            : Request.Cookies[UserHeader];
        var userId = string.IsNullOrWhiteSpace(requestedUser) ? Options.UserId : requestedUser.Trim();

        var claims = new List<Claim>
        {
            new("sub", userId),
            new(AuthorizationPolicies.RoleClaimType, Options.Role),
            new(WorkspaceClaim, Options.WorkspaceId),
        };
        if (!userId.StartsWith("noname-", StringComparison.Ordinal))
        {
            claims.Add(new Claim("email", $"{userId}@example.com"));
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
