using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 每張表可開關簽核，預設關閉。已經有資料送審過的表保持開啟，原本的簽核流程不受影響。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261110090000_AddTableApprovalEnabled")]
public sealed class AddTableApprovalEnabled : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<bool>(
            name: "ApprovalEnabled",
            table: "tables",
            nullable: false,
            defaultValue: false);
        migration.Sql("""
            UPDATE tables SET "ApprovalEnabled" = TRUE
            WHERE "Id" IN (SELECT DISTINCT "TableId" FROM records WHERE "Approval" IS NOT NULL AND "Approval" <> 'null'::jsonb);
            """);
    }

    protected override void Down(MigrationBuilder migration) =>
        migration.DropColumn(name: "ApprovalEnabled", table: "tables");
}
