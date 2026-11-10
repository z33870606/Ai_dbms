using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 格線底部合計可逐欄關閉（例如單價加起來沒意義）。存在資料表上，所有人共用；既有表預設全部顯示。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261110100000_AddHiddenTotals")]
public sealed class AddHiddenTotals : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.AddColumn<Guid[]>(
            name: "HiddenTotalFieldIds",
            table: "tables",
            type: "uuid[]",
            nullable: false,
            defaultValueSql: "'{}'::uuid[]");

    protected override void Down(MigrationBuilder migration) =>
        migration.DropColumn(name: "HiddenTotalFieldIds", table: "tables");
}
