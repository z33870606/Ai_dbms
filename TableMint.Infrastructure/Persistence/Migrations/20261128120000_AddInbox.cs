using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 收件匣：
/// - inbox_settings：哪些表是客戶、訂單、明細、商品（一個工作區一份）。
/// - inbox_items：貼上的訊息、分析出的提案與處理狀態。
/// - inbox_alias_rules：有範圍的別名規則（說法 → 某筆資料，可限定往來對象）。
/// - record_changes.SourceRef：修改紀錄的出處（例如 inbox:{訊息 Id}），既有紀錄留空。
/// 三張新表都隨工作區永久刪除一起刪。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261128120000_AddInbox")]
public sealed class AddInbox : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<string>(
            name: "SourceRef",
            table: "record_changes",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migration.CreateTable(
            name: "inbox_settings",
            columns: table => new
            {
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                Definition = table.Column<JsonElement>(type: "jsonb", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox_settings", x => x.TenantId);
                table.ForeignKey("FK_inbox_settings_workspaces_TenantId", x => x.TenantId, "workspaces", "Id", onDelete: ReferentialAction.Cascade);
            });

        migration.CreateTable(
            name: "inbox_items",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Proposal = table.Column<JsonElement>(type: "jsonb", nullable: true),
                Written = table.Column<JsonElement>(type: "jsonb", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ResolvedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Version = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox_items", x => x.Id);
                table.ForeignKey("FK_inbox_items_workspaces_TenantId", x => x.TenantId, "workspaces", "Id", onDelete: ReferentialAction.Cascade);
            });
        migration.CreateIndex(name: "IX_inbox_items_TenantId_CreatedAt", table: "inbox_items", columns: ["TenantId", "CreatedAt"]);

        migration.CreateTable(
            name: "inbox_alias_rules",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                Term = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                TargetTableId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                ScopeTableId = table.Column<Guid>(type: "uuid", nullable: true),
                ScopeRecordId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                SourceItemId = table.Column<Guid>(type: "uuid", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox_alias_rules", x => x.Id);
                table.ForeignKey("FK_inbox_alias_rules_workspaces_TenantId", x => x.TenantId, "workspaces", "Id", onDelete: ReferentialAction.Cascade);
            });
        migration.CreateIndex(name: "IX_inbox_alias_rules_TenantId", table: "inbox_alias_rules", column: "TenantId");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropTable(name: "inbox_alias_rules");
        migration.DropTable(name: "inbox_items");
        migration.DropTable(name: "inbox_settings");
        migration.DropColumn(name: "SourceRef", table: "record_changes");
    }
}
