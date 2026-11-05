using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TableMint.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext)), Migration("20261105090000_AddTransferReceipts")]
public sealed class AddTransferReceipts : Migration
{
    protected override void Up(MigrationBuilder migration) =>
        migration.CreateTable("transfer_receipts", table => new {
            TenantId = table.Column<Guid>(nullable: false),
            OperationId = table.Column<Guid>(nullable: false),
            Kind = table.Column<string>(maxLength: 20, nullable: false),
            RequestHash = table.Column<string>(maxLength: 64, nullable: false),
            TableId = table.Column<Guid>(nullable: false)
        }, constraints: table => table.PrimaryKey("PK_transfer_receipts", row => new { row.TenantId, row.OperationId }));

    protected override void Down(MigrationBuilder migration) => migration.DropTable("transfer_receipts");
}
