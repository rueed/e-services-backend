using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddOvertimeReviewFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OvertimeRequests_Users_ApprovedBy",
                table: "OvertimeRequests");

            migrationBuilder.RenameColumn(
                name: "ApprovedBy",
                table: "OvertimeRequests",
                newName: "ReviewedBy");

            migrationBuilder.RenameColumn(
                name: "ApprovedAt",
                table: "OvertimeRequests",
                newName: "ReviewedAt");

            migrationBuilder.RenameIndex(
                name: "IX_OvertimeRequests_ApprovedBy",
                table: "OvertimeRequests",
                newName: "IX_OvertimeRequests_ReviewedBy");

            migrationBuilder.AddColumn<string>(
                name: "CompensationType",
                table: "OvertimeRequests",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_OvertimeRequests_Users_ReviewedBy",
                table: "OvertimeRequests",
                column: "ReviewedBy",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OvertimeRequests_Users_ReviewedBy",
                table: "OvertimeRequests");

            migrationBuilder.DropColumn(
                name: "CompensationType",
                table: "OvertimeRequests");

            migrationBuilder.RenameColumn(
                name: "ReviewedBy",
                table: "OvertimeRequests",
                newName: "ApprovedBy");

            migrationBuilder.RenameColumn(
                name: "ReviewedAt",
                table: "OvertimeRequests",
                newName: "ApprovedAt");

            migrationBuilder.RenameIndex(
                name: "IX_OvertimeRequests_ReviewedBy",
                table: "OvertimeRequests",
                newName: "IX_OvertimeRequests_ApprovedBy");

            migrationBuilder.AddForeignKey(
                name: "FK_OvertimeRequests_Users_ApprovedBy",
                table: "OvertimeRequests",
                column: "ApprovedBy",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
