using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TableMint.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLinkFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LinkedTableId",
                table: "fields",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_fields_LinkedTableId",
                table: "fields",
                column: "LinkedTableId");

            migrationBuilder.AddForeignKey(
                name: "FK_fields_tables_LinkedTableId",
                table: "fields",
                column: "LinkedTableId",
                principalTable: "tables",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_fields_tables_LinkedTableId",
                table: "fields");

            migrationBuilder.DropIndex(
                name: "IX_fields_LinkedTableId",
                table: "fields");

            migrationBuilder.DropColumn(
                name: "LinkedTableId",
                table: "fields");
        }
    }
}
