using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 計算欄可設定結果的小數位數（四捨五入後存入資料）。既有欄位為 null＝不限，結果不變。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261111090000_AddFieldDecimals")]
public sealed class AddFieldDecimals : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.AddColumn<int>(
            name: "Decimals",
            table: "fields",
            type: "integer",
            nullable: true);

    protected override void Down(MigrationBuilder migration) =>
        migration.DropColumn(name: "Decimals", table: "fields");
}
