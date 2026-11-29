using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using TableMint.Application.Abstractions;
using TableMint.Application.Imports;
using TableMint.Application.Presets;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Infrastructure.Persistence;
using TableMint.WebApi.Runtime;

var builder = WebApplication.CreateBuilder(args);
var authgearEnabled = builder.Configuration.GetValue("Authgear:Enabled", true);
var authgearEndpoint = builder.Configuration["Authgear:Endpoint"]?.TrimEnd('/');
var authgearClientId = builder.Configuration["Authgear:ClientId"];
var authgearAudience = builder.Configuration["Authgear:Audience"];
var bypassRequested = builder.Configuration.GetValue("Authentication:BypassAuth", false);
var bypassEnvironment = builder.Environment.IsEnvironment("Testing")
    || builder.Environment.IsDevelopment();

// 略過 Authgear JWT 只允許 Testing 與 Development，而且必須明確打開 Authentication:BypassAuth。
// 其他環境（含 Production）只要看到這個開關就拒絕啟動。
if (bypassRequested && !bypassEnvironment)
{
    throw new InvalidOperationException(
        "Authentication:BypassAuth is not allowed outside the Testing and Development environments.");
}

var bypassAuth = bypassRequested && bypassEnvironment;
// 多工作區：正式登入，或免登入驗證環境（X-Test-User 扮成員、X-Workspace-Id 切換工作區），兩者走同一套工作區判斷。
var multiWorkspace = authgearEnabled || bypassAuth;

if (authgearEnabled && !bypassAuth && string.IsNullOrWhiteSpace(authgearEndpoint))
{
    throw new InvalidOperationException("Authgear:Endpoint is required when authentication is enabled.");
}

// 關閉登入時所有請求共用同一個 Tenant 且不檢查角色，只能用於本機開發與測試。
if (!authgearEnabled && builder.Environment.IsProduction())
{
    throw new InvalidOperationException(
        "Authgear:Enabled=false is not allowed in the Production environment.");
}

// Add services to the container.

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
if (bypassAuth)
{
    if (builder.Configuration["TableMint:DefaultTenantId"] is not string defaultWorkspaceId
        || !Guid.TryParse(defaultWorkspaceId, out _))
    {
        throw new InvalidOperationException(
            "TableMint:DefaultTenantId must be a valid GUID when authentication bypass is enabled.");
    }

    builder.Services
        .AddAuthentication(BypassAuthenticationHandler.SchemeName)
        .AddScheme<BypassAuthenticationOptions, BypassAuthenticationHandler>(
            BypassAuthenticationHandler.SchemeName,
            options =>
            {
                options.UserId = BypassAuthenticationHandler.DefaultUserId;
                options.Role = "admin";
                options.WorkspaceId = defaultWorkspaceId;
            });
}
else
{
    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.Authority = authgearEndpoint;
            options.RequireHttpsMetadata = authgearEnabled;
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = authgearEndpoint,
                // 設定 Authgear:Audience 後才驗證 aud；未設定時維持原本行為，避免既有部署突然全部 401。
                ValidateAudience = !string.IsNullOrWhiteSpace(authgearAudience),
                ValidAudience = authgearAudience,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                NameClaimType = "email",
                RoleClaimType = AuthorizationPolicies.RoleClaimType,
            };
        });
}
builder.Services.AddAuthorization(options =>
{
    AddRolePolicy(options, AuthorizationPolicies.ReadData, AuthorizationPolicies.Readers);
    AddRolePolicy(options, AuthorizationPolicies.EditRecords, AuthorizationPolicies.Editors);
    AddRolePolicy(options, AuthorizationPolicies.ManageSchema, AuthorizationPolicies.Administrators);
});
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddScoped<ITableRepository, PostgresTableRepository>();
builder.Services.AddScoped<IRecordRepository, PostgresRecordRepository>();
builder.Services.AddScoped<IUnitOfWork, EfUnitOfWork>();
builder.Services.AddScoped<IWorkspaceProvisioner, PostgresWorkspaceProvisioner>();
builder.Services.AddScoped<IWorkspaceMembership, PostgresWorkspaceMembership>();
builder.Services.AddScoped<TableManagement>();
builder.Services.AddScoped<FieldConversion>();
builder.Services.AddScoped<RecordManagement>();
builder.Services.AddScoped<TableMint.Application.History.IRecordHistoryStore, PostgresRecordHistoryStore>();
builder.Services.AddScoped<TableMint.Application.History.RecordHistoryManagement>();
builder.Services.AddScoped<TableMint.Application.Records.IViewRepository, PostgresViewRepository>();
builder.Services.AddScoped<TableMint.Application.Records.SavedViewManagement>();
builder.Services.AddScoped<TableMint.Application.Records.IReportRepository, PostgresReportRepository>();
builder.Services.AddScoped<TableMint.Application.Records.ReportManagement>();
builder.Services.AddScoped<TableMint.Application.Dashboards.IDashboardRepository, PostgresDashboardRepository>();
builder.Services.AddScoped<TableMint.Application.Dashboards.ListHighlighting>();
builder.Services.AddScoped<TableMint.Application.Dashboards.DashboardManagement>();
builder.Services.AddScoped<TableMint.Application.JobRoles.IJobRoleRepository, PostgresJobRoleRepository>();
builder.Services.AddScoped<TableMint.Application.JobRoles.JobRoleManagement>();
builder.Services.AddScoped<TableMint.Application.JobRoles.IPageViewerContext, CurrentPageViewer>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<TableMint.Application.Records.IApprovalRepository, PostgresApprovalRepository>();
builder.Services.AddScoped<TableMint.Application.Records.IAutomationStore, PostgresAutomationStore>();
builder.Services.AddScoped<TableMint.Application.Records.IAutomationEngine, TableMint.Application.Records.AutomationEngine>();
builder.Services.AddScoped<TableMint.Application.Records.AutomationManagement>();
builder.Services.AddScoped<TableMint.Application.Records.ApprovalManagement>();
builder.Services.AddScoped<TableImport>();
builder.Services.AddScoped<ImportRelations>();
builder.Services.AddScoped<TransferExecution>();
builder.Services.AddScoped<RecordImport>();
builder.Services.AddScoped<TableMint.Application.Templates.TemplateCenter>();
builder.Services.AddScoped<TableMint.Application.Inbox.IInboxRepository, TableMint.Infrastructure.Persistence.PostgresInboxRepository>();
builder.Services.AddScoped<TableMint.Application.Inbox.InboxCandidateSearch>();
// 收件匣的理解與判斷：目前是以規則模擬的 AI；換成真正的模型只要換這一行。
builder.Services.AddSingleton<TableMint.Application.Inbox.IInboxInterpreter, TableMint.Application.Inbox.SimulatedInboxInterpreter>();
builder.Services.AddScoped<TableMint.Application.Inbox.InboxManagement>();
builder.Services.AddScoped<ITransferReceiptStore, PostgresTransferReceiptStore>();
builder.Services.AddScoped<TableMint.Infrastructure.Imports.WorkbookExport>();
builder.Services.AddScoped<FieldPresetManagement>();
builder.Services.AddScoped<IFieldPresetRepository, PostgresFieldPresetRepository>();
builder.Services.AddSingleton<DynamicValidator>();
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddScoped<CurrentWorkspaceContext>();
if (multiWorkspace)
{
    builder.Services.AddScoped<ITenantContext>(serviceProvider =>
        serviceProvider.GetRequiredService<CurrentWorkspaceContext>());
}
else
{
    builder.Services.AddSingleton<ITenantContext>(serviceProvider =>
        new ConfiguredTenantContext(
            serviceProvider.GetRequiredService<IConfiguration>()));
}
builder.Services.AddScoped<DemoDataSeeder>();
builder.Services.AddSingleton(new VerifyMode(bypassAuth));
builder.Services.AddScoped<TableMint.Application.Formulas.IDateDependentTenants, TableMint.Infrastructure.Persistence.PostgresDateDependentTenants>();
builder.Services.AddScoped<TableMint.Application.Formulas.DailyRecompute>();
// 「近 N 天」的統計每天重算；自動化測試（Testing）不跑背景工作，由測試直接呼叫 DailyRecompute。
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddHostedService<DailyRecomputeService>();
}

var app = builder.Build();

if (bypassAuth)
{
    app.Logger.LogWarning(
        "Authentication bypass is enabled for the {Environment} environment. Authgear JWT validation is not used.",
        app.Environment.EnvironmentName);
}

var applyMigrations = app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
if (applyMigrations)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

if (!authgearEnabled)
{
    // 關閉登入時所有寫入共用 DefaultTenantId，必須先有對應的 Workspace 列，否則 tables 外鍵會失敗。
    // 必須在 migration 之後執行，全新資料庫才有 workspaces 表。
    await using var localScope = app.Services.CreateAsyncScope();
    var dbContext = localScope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (await dbContext.Database.CanConnectAsync())
    {
        var tenantId = Guid.Parse(app.Configuration["TableMint:DefaultTenantId"]!);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO workspaces ("Id", "Name", "CreatedAt")
            VALUES ({tenantId}, {LocalWorkspaceMiddleware.WorkspaceName}, {DateTimeOffset.UtcNow})
            ON CONFLICT ("Id") DO NOTHING;
            """);
        if (bypassAuth)
        {
            // 免登入驗證環境：沒帶 X-Test-User 的預設身分是這個工作區的管理者，才能在成員面板邀請其他測試身分、指派職務。
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO workspace_members ("WorkspaceId", "UserId", "Role", "DisplayName", "JoinedAt")
                VALUES ({tenantId}, {BypassAuthenticationHandler.DefaultUserId}, {"admin"}, {"本機管理者"}, {DateTimeOffset.UtcNow})
                ON CONFLICT ("WorkspaceId", "UserId") DO NOTHING;
                """);
            // 這個工作區當成預設身分的個人工作區：不帶 X-Workspace-Id 時進這裡，也不會另外建一個空的個人工作區。
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE workspaces SET "PersonalOwnerUserId" = {BypassAuthenticationHandler.DefaultUserId}
                WHERE "Id" = {tenantId} AND "PersonalOwnerUserId" IS NULL
                  AND NOT EXISTS (SELECT 1 FROM workspaces WHERE "PersonalOwnerUserId" = {BypassAuthenticationHandler.DefaultUserId});
                """);
        }
    }
}

if (applyMigrations && app.Configuration.GetValue<bool>("SeedData:Enabled"))
{
    await using var scope = app.Services.CreateAsyncScope();
    if (multiWorkspace && !authgearEnabled)
    {
        // 免登入驗證環境：範例資料建在預設工作區，以管理者身分建立。
        scope.ServiceProvider.GetRequiredService<CurrentWorkspaceContext>().Initialize(new WorkspaceAccess(
            Guid.Parse(app.Configuration["TableMint:DefaultTenantId"]!),
            LocalWorkspaceMiddleware.WorkspaceName,
            WorkspaceRoles.Admin,
            IsPersonal: bypassAuth));
    }

    await scope.ServiceProvider
        .GetRequiredService<DemoDataSeeder>()
        .SeedAsync();
}

app.UseExceptionHandler();

// 只有 compose.ui.yaml 會設定 Vite:DevServer。沒設定時仍提供 wwwroot 裡編譯好的畫面。
var viteDevServer = app.Configuration["Vite:DevServer"];
if (!string.IsNullOrWhiteSpace(viteDevServer))
{
    app.UseWebSockets();
    app.UseMiddleware<ViteDevServerProxy>(viteDevServer);
}
else
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.MapOpenApi();
app.MapGet("/health", () => Results.Text("healthy"));
app.MapGet("/swagger", () => Results.Content(
    """
    <!doctype html>
    <html lang="zh-Hant">
    <head>
      <meta charset="utf-8">
      <meta name="viewport" content="width=device-width, initial-scale=1">
      <title>TableMint API</title>
      <link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/swagger-ui-dist@5/swagger-ui.css">
      <style>
        .token-bar { padding: 14px 20px; display: flex; gap: 8px; align-items: center; background: #eaf5ef; font-family: sans-serif; }
        .token-bar input { min-width: 280px; flex: 1; padding: 9px 11px; border: 1px solid #b8c9bf; border-radius: 6px; }
        .token-bar button { padding: 9px 14px; border: 0; border-radius: 6px; color: white; background: #218a61; cursor: pointer; }
      </style>
    </head>
    <body>
      <div class="token-bar">
        <strong>Authgear Access Token</strong>
        <input id="access-token" type="password" placeholder="貼上 JWT，不要包含 Bearer">
        <input id="workspace-id" placeholder="Workspace ID（可選）">
        <button id="apply-token" type="button">套用</button>
      </div>
      <div id="swagger-ui"></div>
      <script src="https://cdn.jsdelivr.net/npm/swagger-ui-dist@5/swagger-ui-bundle.js"></script>
      <script>
        const tokenInput = document.querySelector('#access-token');
        const workspaceInput = document.querySelector('#workspace-id');
        tokenInput.value = sessionStorage.getItem('tablemint_access_token') || '';
        workspaceInput.value = sessionStorage.getItem('tablemint_workspace_id') || '';
        document.querySelector('#apply-token').addEventListener('click', () => {
          sessionStorage.setItem('tablemint_access_token', tokenInput.value.trim());
          sessionStorage.setItem('tablemint_workspace_id', workspaceInput.value.trim());
        });
        SwaggerUIBundle({
          url: '/openapi/v1.json',
          dom_id: '#swagger-ui',
          deepLinking: true,
          requestInterceptor: request => {
            const token = sessionStorage.getItem('tablemint_access_token');
            const workspaceId = sessionStorage.getItem('tablemint_workspace_id');
            if (token) request.headers.Authorization = `Bearer ${token}`;
            if (workspaceId) request.headers['X-Workspace-Id'] = workspaceId;
            return request;
          }
        });
      </script>
    </body>
    </html>
    """,
    "text/html"));

app.UseHttpsRedirection();

app.UseAuthentication();
// 修改紀錄的操作者：與簽核相同取登入者 sub，顯示名稱取 name 或 email；未登入（本機免登入）時留空。
app.Use(async (context, next) =>
{
    using var actor = TableMint.Application.History.ChangeAmbient.As(
        context.User.FindFirstValue("sub"),
        context.User.FindFirstValue("name") ?? context.User.FindFirstValue("email"));
    await next(context);
});
if (multiWorkspace)
{
    app.UseMiddleware<WorkspaceResolutionMiddleware>();
}
else
{
    app.UseMiddleware<LocalWorkspaceMiddleware>();
}
app.UseAuthorization();

app.MapGet("/api/auth/config", () => Results.Ok(new
{
    enabled = authgearEnabled && !bypassAuth,
    // 免登入但可切換工作區（驗證環境）：前端照登入模式列出工作區、送 X-Workspace-Id。
    workspaces = multiWorkspace,
    // 驗證環境（免登入）才有示範身分切換；正式環境不會出現。
    demoIdentities = bypassAuth,
    endpoint = authgearEndpoint,
    clientId = authgearClientId,
})).AllowAnonymous();
app.MapGet("/api/auth/me", async (
    ClaimsPrincipal user,
    CurrentWorkspaceContext workspace,
    IWorkspaceMembership membership,
    TableMint.Application.JobRoles.IJobRoleRepository jobRoles,
    TableMint.Application.JobRoles.IPageViewerContext viewers,
    CancellationToken cancellationToken) =>
{
    var userId = user.FindFirstValue("sub");
    var members = await membership.ListMembersAsync(workspace.Access.WorkspaceId, cancellationToken);
    var self = members.FirstOrDefault(member => member.UserId == userId);
    var viewer = await viewers.GetAsync(cancellationToken);
    Guid[] mine = userId is null || self is null
        ? []
        : await jobRoles.GetMemberRolesAsync(workspace.Access.WorkspaceId, userId, cancellationToken);
    var myRoles = (await jobRoles.ListAsync(workspace.Access.WorkspaceId, cancellationToken))
        .Where(role => mine.Contains(role.Id))
        .Select(role => new { role.Id, role.Name, role.CanOpenTables })
        .ToArray();
    return Results.Ok(new
    {
        id = userId,
        email = user.FindFirstValue("email"),
        name = user.FindFirstValue("name"),
        displayName = self?.DisplayName,
        authgearRoles = user.FindAll(AuthorizationPolicies.RoleClaimType)
            .Select(claim => claim.Value)
            .Distinct()
            .ToArray(),
        roles = new[] { workspace.Access.Role },
        // 職務決定看得到哪些頁面；canOpenTables 決定側欄是否列出資料表與關聯圖（管理者一律可以）。
        jobRoles = myRoles,
        canOpenTables = viewer.IsAdmin || viewer.CanOpenTables,
        workspace = new
        {
            id = workspace.Access.WorkspaceId,
            name = workspace.Access.WorkspaceName,
            role = workspace.Access.Role,
        },
    });
}).RequireAuthorization(AuthorizationPolicies.ReadData);

app.MapControllers();
if (string.IsNullOrWhiteSpace(viteDevServer))
{
    app.MapFallbackToFile("index.html");
}

void AddRolePolicy(
    Microsoft.AspNetCore.Authorization.AuthorizationOptions options,
    string name,
    string[] roles)
{
    options.AddPolicy(name, policy =>
    {
        if (authgearEnabled)
        {
            policy.RequireAuthenticatedUser();
            policy.RequireAssertion(context =>
            {
                if (context.User.Identity?.IsAuthenticated != true)
                {
                    return false;
                }

                if (context.Resource is not HttpContext httpContext)
                {
                    return false;
                }

                var workspace = httpContext.RequestServices
                    .GetRequiredService<CurrentWorkspaceContext>();
                return roles.Contains(
                    workspace.Access.Role,
                    StringComparer.OrdinalIgnoreCase);
            });
        }
        else
        {
            // 關閉登入：LocalWorkspaceMiddleware 已決定角色（沒有身分＝管理者；X-Test-User 是成員時用他的角色）。
            policy.RequireAssertion(context =>
                context.Resource is not HttpContext httpContext
                || httpContext.RequestServices.GetRequiredService<CurrentWorkspaceContext>() is not { IsResolved: true } workspace
                || roles.Contains(workspace.Access.Role, StringComparer.OrdinalIgnoreCase));
        }
    });
}

app.Run();

public partial class Program;
