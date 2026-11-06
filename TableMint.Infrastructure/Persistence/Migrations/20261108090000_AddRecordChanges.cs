using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 第 8 階段：資料修改紀錄。只新增表，不動既有資料；已刪除的資料原本就以 DeletedAt 保留，
/// 回收區直接列出它們（建立此表前刪除的資料沒有刪除者紀錄）。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261108090000_AddRecordChanges")]
public sealed class AddRecordChanges : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.CreateTable("record_changes", table => new
        {
            Id = table.Column<Guid>(nullable: false),
            TenantId = table.Column<Guid>(nullable: false),
            TableId = table.Column<Guid>(nullable: false),
            RecordId = table.Column<Guid>(nullable: false),
            Kind = table.Column<string>(maxLength: 20, nullable: false),
            Source = table.Column<string>(maxLength: 20, nullable: false),
            ActorId = table.Column<string>(maxLength: 200, nullable: true),
            ActorName = table.Column<string>(maxLength: 200, nullable: true),
            At = table.Column<DateTimeOffset>(nullable: false),
            Version = table.Column<int>(nullable: false),
            Changes = table.Column<JsonElement>(type: "jsonb", nullable: false),
        }, constraints: table => table.PrimaryKey("PK_record_changes", row => row.Id));
        migration.CreateIndex(
            "IX_record_changes_TenantId_TableId_RecordId_At",
            "record_changes",
            ["TenantId", "TableId", "RecordId", "At"]);
        // 回收區依刪除時間列出某表已刪除的資料。
        migration.Sql("""CREATE INDEX "IX_records_deleted" ON records ("TenantId", "TableId", "DeletedAt" DESC) WHERE "DeletedAt" IS NOT NULL;""");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.Sql("""DROP INDEX IF EXISTS "IX_records_deleted";""");
        migration.DropTable("record_changes");
    }
}
