using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 統計明細表可設定統計方式（加總、平均）、條件與期間（jsonb）。既有欄位為 null＝加總全部，結果不變。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261128090000_AddRollupOptions")]
public sealed class AddRollupOptions : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.AddColumn<string>(
            name: "RollupOptions",
            table: "fields",
            type: "jsonb",
            nullable: true);

    protected override void Down(MigrationBuilder migration) =>
        migration.DropColumn(name: "RollupOptions", table: "fields");
}
