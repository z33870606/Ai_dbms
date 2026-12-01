using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

/// <summary>
/// 邀請可以帶備註名稱（例如「小陳」）與加入時一起給的職務（第三批第 13 項）。既有邀請沒有備註、沒有職務，照舊可用。
/// </summary>
[DbContext(typeof(AppDbContext)), Migration("20261201150000_AddInvitationNoteAndJobRoles")]
public sealed class AddInvitationNoteAndJobRoles : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<string>(
            name: "Note",
            table: "workspace_invitations",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);
        migration.AddColumn<Guid[]>(
            name: "JobRoleIds",
            table: "workspace_invitations",
            type: "uuid[]",
            nullable: false,
            defaultValueSql: "'{}'::uuid[]");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropColumn(name: "Note", table: "workspace_invitations");
        migration.DropColumn(name: "JobRoleIds", table: "workspace_invitations");
    }
}
