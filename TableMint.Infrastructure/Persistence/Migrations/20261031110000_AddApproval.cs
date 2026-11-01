using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace TableMint.Infrastructure.Persistence.Migrations;
[DbContext(typeof(AppDbContext)), Migration("20261031110000_AddApproval")]
public sealed class AddApproval : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<JsonElement>("Approval", "records", type: "jsonb", nullable: true);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("Approval", "records");
}
