using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 儀表板升級為頁面，加上職務：
/// - dashboards.RoleIds：頁面給哪些職務看；既有儀表板補空陣列＝全部成員都看得到，內容不變。
/// - job_roles：工作區的職務（倉管、出貨……），可勾「也能開資料表」。
/// - workspace_member_job_roles：成員與職務（多對多），成員或職務刪除時一起刪。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261123090000_AddPagesAndJobRoles")]
public sealed class AddPagesAndJobRoles : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<Guid[]>(
            name: "RoleIds",
            table: "dashboards",
            type: "uuid[]",
            nullable: false,
            defaultValueSql: "'{}'::uuid[]");

        migration.CreateTable(
            name: "job_roles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                CanOpenTables = table.Column<bool>(type: "boolean", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_job_roles", x => x.Id);
                table.ForeignKey(
                    name: "FK_job_roles_workspaces_TenantId",
                    column: x => x.TenantId,
                    principalTable: "workspaces",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
        migration.CreateIndex(
            name: "IX_job_roles_TenantId_Name",
            table: "job_roles",
            columns: ["TenantId", "Name"],
            unique: true);

        migration.CreateTable(
            name: "workspace_member_job_roles",
            columns: table => new
            {
                WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                JobRoleId = table.Column<Guid>(type: "uuid", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_workspace_member_job_roles", x => new { x.WorkspaceId, x.UserId, x.JobRoleId });
                table.ForeignKey(
                    name: "FK_workspace_member_job_roles_job_roles_JobRoleId",
                    column: x => x.JobRoleId,
                    principalTable: "job_roles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_workspace_member_job_roles_workspace_members_WorkspaceId_UserId",
                    columns: x => new { x.WorkspaceId, x.UserId },
                    principalTable: "workspace_members",
                    principalColumns: ["WorkspaceId", "UserId"],
                    onDelete: ReferentialAction.Cascade);
            });
        migration.CreateIndex(
            name: "IX_workspace_member_job_roles_JobRoleId",
            table: "workspace_member_job_roles",
            column: "JobRoleId");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropTable(name: "workspace_member_job_roles");
        migration.DropTable(name: "job_roles");
        migration.DropColumn(name: "RoleIds", table: "dashboards");
    }
}
