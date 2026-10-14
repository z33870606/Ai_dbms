using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TableMint.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLookupFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LookupSourceFieldId",
                table: "fields",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LookupTargetFieldId",
                table: "fields",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_fields_LookupSourceFieldId",
                table: "fields",
                column: "LookupSourceFieldId");

            migrationBuilder.AddForeignKey(
                name: "FK_fields_fields_LookupSourceFieldId",
                table: "fields",
                column: "LookupSourceFieldId",
                principalTable: "fields",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_fields_fields_LookupSourceFieldId",
                table: "fields");

            migrationBuilder.DropIndex(
                name: "IX_fields_LookupSourceFieldId",
                table: "fields");

            migrationBuilder.DropColumn(
                name: "LookupSourceFieldId",
                table: "fields");

            migrationBuilder.DropColumn(
                name: "LookupTargetFieldId",
                table: "fields");
        }
    }
}
