using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TableMint.Infrastructure.Persistence;

#nullable disable

namespace TableMint.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// 每張 Table 可指定一個欄位作為「這筆資料叫什麼」，Link 選單與徽章顯示它。
    /// 新欄位可為 null，既有資料維持「第一個文字欄」的舊行為；回復時直接移除欄位即可，不影響 records。
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261030120000_AddTableDisplayField")]
    public partial class AddTableDisplayField : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DisplayFieldId",
                table: "tables",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DisplayFieldId",
                table: "tables");
        }
    }
}
