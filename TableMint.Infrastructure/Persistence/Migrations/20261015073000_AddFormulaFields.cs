using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TableMint.Infrastructure.Persistence;

#nullable disable

namespace TableMint.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261015073000_AddFormulaFields")]
    public partial class AddFormulaFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Expression",
                table: "fields",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RollupLinkFieldId",
                table: "fields",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RollupSourceFieldId",
                table: "fields",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_fields_RollupLinkFieldId",
                table: "fields",
                column: "RollupLinkFieldId");

            migrationBuilder.CreateIndex(
                name: "IX_fields_RollupSourceFieldId",
                table: "fields",
                column: "RollupSourceFieldId");

            migrationBuilder.AddForeignKey(
                name: "FK_fields_fields_RollupLinkFieldId",
                table: "fields",
                column: "RollupLinkFieldId",
                principalTable: "fields",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_fields_fields_RollupSourceFieldId",
                table: "fields",
                column: "RollupSourceFieldId",
                principalTable: "fields",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_fields_fields_RollupLinkFieldId",
                table: "fields");

            migrationBuilder.DropForeignKey(
                name: "FK_fields_fields_RollupSourceFieldId",
                table: "fields");

            migrationBuilder.DropIndex(
                name: "IX_fields_RollupLinkFieldId",
                table: "fields");

            migrationBuilder.DropIndex(
                name: "IX_fields_RollupSourceFieldId",
                table: "fields");

            migrationBuilder.DropColumn(
                name: "Expression",
                table: "fields");

            migrationBuilder.DropColumn(
                name: "RollupLinkFieldId",
                table: "fields");

            migrationBuilder.DropColumn(
                name: "RollupSourceFieldId",
                table: "fields");
        }
    }
}
