using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261031100000_AddSavedViews")]
public sealed class AddSavedViews : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("views", columns: t => new
        {
            Id = t.Column<Guid>(nullable: false), TenantId = t.Column<Guid>(nullable: false),
            TableId = t.Column<Guid>(nullable: false), Name = t.Column<string>(maxLength: 200, nullable: false),
            Definition = t.Column<JsonElement>(type: "jsonb", nullable: false), Version = t.Column<int>(nullable: false),
        }, constraints: t => { t.PrimaryKey("PK_views", v => v.Id); t.ForeignKey("FK_views_tables_TableId", v => v.TableId, "tables", "Id", onDelete: ReferentialAction.Cascade); });
        migrationBuilder.CreateIndex("IX_views_TenantId_TableId", "views", new[] { "TenantId", "TableId" });
        migrationBuilder.CreateIndex("IX_views_TableId", "views", "TableId");
    }
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("views");
}
