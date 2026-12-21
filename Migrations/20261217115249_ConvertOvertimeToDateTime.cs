using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class ConvertOvertimeToDateTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.OvertimeRequests WITH (TABLOCKX, HOLDLOCK))
                    THROW 50001, 'OvertimeRequests must be empty before changing the interval format.', 1;
                """);

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "OvertimeRequests");

            migrationBuilder.DropColumn(
                name: "EndTime",
                table: "OvertimeRequests");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "OvertimeRequests");

            migrationBuilder.DropColumn(
                name: "StartTime",
                table: "OvertimeRequests");

            migrationBuilder.AddColumn<DateTime>(
                name: "EndDateTime",
                table: "OvertimeRequests",
                type: "datetime2",
                nullable: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "StartDateTime",
                table: "OvertimeRequests",
                type: "datetime2",
                nullable: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.OvertimeRequests WITH (TABLOCKX, HOLDLOCK))
                    THROW 50001, 'OvertimeRequests must be empty before changing the interval format.', 1;
                """);

            migrationBuilder.DropColumn(
                name: "EndDateTime",
                table: "OvertimeRequests");

            migrationBuilder.DropColumn(
                name: "StartDateTime",
                table: "OvertimeRequests");

            migrationBuilder.AddColumn<DateOnly>(
                name: "EndDate",
                table: "OvertimeRequests",
                type: "date",
                nullable: false);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "EndTime",
                table: "OvertimeRequests",
                type: "time",
                nullable: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "OvertimeRequests",
                type: "date",
                nullable: false);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "StartTime",
                table: "OvertimeRequests",
                type: "time",
                nullable: false);
        }
    }
}
