using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext)), Migration("20261107090000_AddDashboards")]
public sealed class AddDashboards : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.CreateTable("dashboards", table => new
        {
            Id = table.Column<Guid>(nullable: false),
            TenantId = table.Column<Guid>(nullable: false),
            Name = table.Column<string>(maxLength: 100, nullable: false),
            Widgets = table.Column<JsonElement>(type: "jsonb", nullable: false),
            Version = table.Column<int>(nullable: false),
        }, constraints: table => table.PrimaryKey("PK_dashboards", row => row.Id));
        migration.CreateIndex("IX_dashboards_TenantId", "dashboards", "TenantId");
    }

    protected override void Down(MigrationBuilder migration) => migration.DropTable("dashboards");
}
