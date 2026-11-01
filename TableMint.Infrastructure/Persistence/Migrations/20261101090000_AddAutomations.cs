using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TableMint.Infrastructure.Persistence.Migrations;
[DbContext(typeof(AppDbContext)), Migration("20261101090000_AddAutomations")]
public sealed class AddAutomations : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.CreateTable("automation_rules", t => new {
            Id = t.Column<Guid>(nullable:false), TenantId = t.Column<Guid>(nullable:false), TableId = t.Column<Guid>(nullable:false),
            Name = t.Column<string>(maxLength:200, nullable:false), Enabled = t.Column<bool>(nullable:false), Definition = t.Column<JsonElement>(type:"jsonb", nullable:false), Version = t.Column<int>(nullable:false)
        }, constraints: t => t.PrimaryKey("PK_automation_rules", r => r.Id));
        m.CreateIndex("IX_automation_rules_TenantId_TableId", "automation_rules", new[] { "TenantId", "TableId" });
        m.CreateTable("automation_logs", t => new {
            Id = t.Column<Guid>(nullable:false), TenantId = t.Column<Guid>(nullable:false), TableId = t.Column<Guid>(nullable:false), RuleId = t.Column<Guid>(nullable:false), RecordId = t.Column<Guid>(nullable:false),
            Outcome = t.Column<string>(maxLength:20, nullable:false), Error = t.Column<string>(maxLength:2000, nullable:true), At = t.Column<DateTimeOffset>(nullable:false)
        }, constraints: t => t.PrimaryKey("PK_automation_logs", r => r.Id));
        m.CreateIndex("IX_automation_logs_TenantId_TableId_At", "automation_logs", new[] { "TenantId", "TableId", "At" });
    }
    protected override void Down(MigrationBuilder m) { m.DropTable("automation_logs"); m.DropTable("automation_rules"); }
}
