using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 工作區可以刪除（可還原）：DeletedAt 有值時成員都看不到，只列在管理者的「已刪除的工作區」。
/// 既有工作區兩欄都是 null，維持原樣。永久刪除是真的刪掉整列與底下資料，不經過這兩欄。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261126120000_AddWorkspaceDeletedAt")]
public sealed class AddWorkspaceDeletedAt : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<DateTimeOffset>(
            name: "DeletedAt",
            table: "workspaces",
            type: "timestamp with time zone",
            nullable: true);
        migration.AddColumn<string>(
            name: "DeletedByUserId",
            table: "workspaces",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropColumn(name: "DeletedByUserId", table: "workspaces");
        migration.DropColumn(name: "DeletedAt", table: "workspaces");
    }
}
