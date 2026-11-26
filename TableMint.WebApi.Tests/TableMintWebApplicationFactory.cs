using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TableMint.WebApi.Tests;

public class TableMintWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Authentication:BypassAuth", "true");
        // API 測試用記憶體替身，不該碰任何資料庫：指向連不上的位址，啟動時的資料庫初始化會直接略過。
        builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=127.0.0.1;Port=1;Database=tablemint_test_unreachable;Timeout=1");
        builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
        builder.UseSetting("SeedData:Enabled", "false");
    }
}
