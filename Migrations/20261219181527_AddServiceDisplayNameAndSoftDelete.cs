using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddServiceDisplayNameAndSoftDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                schema: "dbo",
                table: "ServiceCatalog",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "Latin1_General_100_CI_AS");

            migrationBuilder.Sql("UPDATE dbo.ServiceCatalog SET DisplayName = Name;");

            migrationBuilder.AlterColumn<string>(
                name: "DisplayName",
                schema: "dbo",
                table: "ServiceCatalog",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true,
                oldCollation: "Latin1_General_100_CI_AS",
                collation: "Latin1_General_100_CI_AS");

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                schema: "dbo",
                table: "ServiceCatalog",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_ServiceCatalog_DisplayName",
                schema: "dbo",
                table: "ServiceCatalog",
                column: "DisplayName",
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ServiceCatalog_DisplayName",
                schema: "dbo",
                table: "ServiceCatalog");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                schema: "dbo",
                table: "ServiceCatalog");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                schema: "dbo",
                table: "ServiceCatalog");
        }
    }
}
