using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 資料區「清單＋表單」左欄清單的摘要欄位（名稱欄後面最多 4 欄）。存在資料表上，所有人共用；既有表是空的＝自動挑選。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261201090000_AddSummaryFields")]
public sealed class AddSummaryFields : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.AddColumn<Guid[]>(
            name: "SummaryFieldIds",
            table: "tables",
            type: "uuid[]",
            nullable: false,
            defaultValueSql: "'{}'::uuid[]");

    protected override void Down(MigrationBuilder migration) =>
        migration.DropColumn(name: "SummaryFieldIds", table: "tables");
}
