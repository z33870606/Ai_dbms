using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 頁面順序由管理者排，整個工作區共用，也決定成員登入先進哪一頁。
/// 既有頁面依原本的名稱順序編號，看起來和升級前一樣。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261126090000_AddPagePosition")]
public sealed class AddPagePosition : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<int>(
            name: "Position",
            table: "dashboards",
            type: "integer",
            nullable: false,
            defaultValue: 0);
        migration.Sql(
            """
            UPDATE dashboards AS d SET "Position" = ordered.position
            FROM (
                SELECT "Id", ROW_NUMBER() OVER (PARTITION BY "TenantId" ORDER BY "Name", "Id") - 1 AS position
                FROM dashboards
            ) AS ordered
            WHERE d."Id" = ordered."Id";
            """);
    }

    protected override void Down(MigrationBuilder migration) =>
        migration.DropColumn(name: "Position", table: "dashboards");
}
