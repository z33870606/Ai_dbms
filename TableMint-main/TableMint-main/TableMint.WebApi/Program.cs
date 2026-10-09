using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using TableMint.Application.Abstractions;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Infrastructure.Persistence;
using TableMint.WebApi.Runtime;

var builder = WebApplication.CreateBuilder(args);
var authgearEnabled = builder.Configuration.GetValue("Authgear:Enabled", true);
var authgearEndpoint = builder.Configuration["Authgear:Endpoint"]?.TrimEnd('/');
var authgearClientId = builder.Configuration["Authgear:ClientId"];

if (authgearEnabled && string.IsNullOrWhiteSpace(authgearEndpoint))
{
    throw new InvalidOperationException("Authgear:Endpoint is required when authentication is enabled.");
}

// Add services to the container.

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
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
            ValidateAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            NameClaimType = "email",
            RoleClaimType = AuthorizationPolicies.RoleClaimType,
        };
    });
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
builder.Services.AddScoped<IWorkspaceProvisioner, PostgresWorkspaceProvisioner>();
builder.Services.AddScoped<TableManagement>();
builder.Services.AddScoped<RecordManagement>();
builder.Services.AddSingleton<DynamicValidator>();
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddScoped<CurrentWorkspaceContext>();
if (authgearEnabled)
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

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await dbContext.Database.MigrateAsync();

    if (app.Configuration.GetValue<bool>("SeedData:Enabled"))
    {
        await scope.ServiceProvider
            .GetRequiredService<DemoDataSeeder>()
            .SeedAsync();
    }
}

app.UseExceptionHandler();

app.UseDefaultFiles();
app.UseStaticFiles();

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
if (authgearEnabled)
{
    app.UseMiddleware<WorkspaceResolutionMiddleware>();
}
app.UseAuthorization();

app.MapGet("/api/auth/config", () => Results.Ok(new
{
    enabled = authgearEnabled,
    endpoint = authgearEndpoint,
    clientId = authgearClientId,
})).AllowAnonymous();
app.MapGet("/api/auth/me", (ClaimsPrincipal user, CurrentWorkspaceContext workspace) => Results.Ok(new
{
    id = user.FindFirstValue("sub"),
    email = user.FindFirstValue("email"),
    name = user.FindFirstValue("name"),
    authgearRoles = user.FindAll(AuthorizationPolicies.RoleClaimType)
        .Select(claim => claim.Value)
        .Distinct()
        .ToArray(),
    roles = new[] { workspace.Access.Role },
    workspace = new
    {
        id = workspace.Access.WorkspaceId,
        name = workspace.Access.WorkspaceName,
        role = workspace.Access.Role,
    },
})).RequireAuthorization();

app.MapControllers();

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
            policy.RequireAssertion(_ => true);
        }
    });
}

app.Run();

public partial class Program;
