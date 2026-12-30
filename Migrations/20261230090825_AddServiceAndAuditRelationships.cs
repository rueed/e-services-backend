using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddServiceAndAuditRelationships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Service",
                table: "ServicesPermission",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                collation: "Latin1_General_100_CI_AS",
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.CreateIndex(
                name: "IX_ServicesPermission_Service",
                table: "ServicesPermission",
                column: "Service");

            migrationBuilder.AddForeignKey(
                name: "FK_AuditLogs_Users_PerformedByUserId",
                table: "AuditLogs",
                column: "PerformedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ServicesPermission_ServiceCatalog_Service",
                table: "ServicesPermission",
                column: "Service",
                principalSchema: "dbo",
                principalTable: "ServiceCatalog",
                principalColumn: "Name",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AuditLogs_Users_PerformedByUserId",
                table: "AuditLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_ServicesPermission_ServiceCatalog_Service",
                table: "ServicesPermission");

            migrationBuilder.DropIndex(
                name: "IX_ServicesPermission_Service",
                table: "ServicesPermission");

            migrationBuilder.AlterColumn<string>(
                name: "Service",
                table: "ServicesPermission",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldCollation: "Latin1_General_100_CI_AS");
        }
    }
}
