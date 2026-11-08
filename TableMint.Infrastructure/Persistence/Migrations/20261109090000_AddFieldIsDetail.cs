using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// Link 欄位記住自己是「明細」（屬於被連到的那一筆）還是「關聯」（只是參考）。
/// 既有資料無法得知當初的意圖，以「母表有加總／計數統計這個連結」當作明細的判斷依據補標記；
/// 其餘維持關聯，管理者之後可在欄位設定調整。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261109090000_AddFieldIsDetail")]
public sealed class AddFieldIsDetail : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<bool>(
            name: "IsDetail",
            table: "fields",
            nullable: false,
            defaultValue: false);
        migration.Sql("""
            UPDATE fields SET "IsDetail" = TRUE
            WHERE "Id" IN (SELECT "RollupLinkFieldId" FROM fields WHERE "RollupLinkFieldId" IS NOT NULL);
            """);
    }

    protected override void Down(MigrationBuilder migration) =>
        migration.DropColumn(name: "IsDetail", table: "fields");
}
