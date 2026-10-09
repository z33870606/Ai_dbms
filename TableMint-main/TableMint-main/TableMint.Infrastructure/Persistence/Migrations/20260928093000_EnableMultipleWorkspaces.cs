using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TableMint.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20260928093000_EnableMultipleWorkspaces")]
public partial class EnableMultipleWorkspaces : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_workspace_members_UserId",
            table: "workspace_members");

        migrationBuilder.AddColumn<string>(
            name: "PersonalOwnerUserId",
            table: "workspaces",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.Sql(
            """
            UPDATE workspaces AS workspace
            SET "PersonalOwnerUserId" = member."UserId"
            FROM workspace_members AS member
            WHERE member."WorkspaceId" = workspace."Id";
            """);

        migrationBuilder.CreateIndex(
            name: "IX_workspace_members_UserId",
            table: "workspace_members",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_workspaces_PersonalOwnerUserId",
            table: "workspaces",
            column: "PersonalOwnerUserId",
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_workspace_members_UserId",
            table: "workspace_members");
        migrationBuilder.DropIndex(
            name: "IX_workspaces_PersonalOwnerUserId",
            table: "workspaces");
        migrationBuilder.DropColumn(
            name: "PersonalOwnerUserId",
            table: "workspaces");
        migrationBuilder.CreateIndex(
            name: "IX_workspace_members_UserId",
            table: "workspace_members",
            column: "UserId",
            unique: true);
    }
}
