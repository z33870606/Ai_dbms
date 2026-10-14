using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TableMint.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20260928090000_LinkTablesToWorkspaces")]
public partial class LinkTablesToWorkspaces : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO workspaces ("Id", "Name", "CreatedAt")
            SELECT DISTINCT "TenantId", '舊版工作區', MIN("CreatedAt")
            FROM tables
            GROUP BY "TenantId"
            ON CONFLICT ("Id") DO NOTHING;
            """);

        migrationBuilder.AddForeignKey(
            name: "FK_tables_workspaces_TenantId",
            table: "tables",
            column: "TenantId",
            principalTable: "workspaces",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_tables_workspaces_TenantId",
            table: "tables");
    }
}
