using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class ExpandOvertimeWorkflowStatuses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "OvertimeRequests",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);

            migrationBuilder.AddCheckConstraint(
                name: "CK_OvertimeRequests_Status",
                table: "OvertimeRequests",
                sql: "[Status] IN ('Submitted', 'ReturnedByManager', 'Approved', 'Rejected')\nOR ([OvertimeType] = 'Project' AND [Status] IN ('ApprovedByManager', 'ReturnedByProjectManager'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.OvertimeRequests WHERE DATALENGTH([Status]) > 40)
                    THROW 50001, 'Cannot roll back while overtime statuses exceed 20 characters.', 1;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OvertimeRequests_Status",
                table: "OvertimeRequests");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "OvertimeRequests",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32);
        }
    }
}
