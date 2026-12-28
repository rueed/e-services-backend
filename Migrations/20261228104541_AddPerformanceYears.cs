using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddPerformanceYears : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Objectives_EmployeeCode",
                table: "Objectives");

            migrationBuilder.AddColumn<int>(
                name: "PerformanceYearId",
                table: "Objectives",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Objectives",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "PerformanceYears",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    StartDate = table.Column<DateTime>(type: "date", nullable: false),
                    EndDate = table.Column<DateTime>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PerformanceYears", x => x.Id);
                });

            // existing objectives go into a 2026 year (version 1), so the foreign key below holds
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM Objectives)
BEGIN
    INSERT INTO PerformanceYears (Name, StartDate, EndDate, CreatedAt)
    VALUES (N'2026', '2026-01-01', '2026-12-31', SYSUTCDATETIME());
    UPDATE Objectives SET PerformanceYearId = SCOPE_IDENTITY(), Version = 1;
END");

            migrationBuilder.CreateIndex(
                name: "IX_Objectives_EmployeeCode_PerformanceYearId_Version",
                table: "Objectives",
                columns: new[] { "EmployeeCode", "PerformanceYearId", "Version" });

            migrationBuilder.CreateIndex(
                name: "IX_Objectives_PerformanceYearId",
                table: "Objectives",
                column: "PerformanceYearId");

            migrationBuilder.CreateIndex(
                name: "IX_PerformanceYears_Name",
                table: "PerformanceYears",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Objectives_PerformanceYears_PerformanceYearId",
                table: "Objectives",
                column: "PerformanceYearId",
                principalTable: "PerformanceYears",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Objectives_PerformanceYears_PerformanceYearId",
                table: "Objectives");

            migrationBuilder.DropTable(
                name: "PerformanceYears");

            migrationBuilder.DropIndex(
                name: "IX_Objectives_EmployeeCode_PerformanceYearId_Version",
                table: "Objectives");

            migrationBuilder.DropIndex(
                name: "IX_Objectives_PerformanceYearId",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "PerformanceYearId",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Objectives");

            migrationBuilder.CreateIndex(
                name: "IX_Objectives_EmployeeCode",
                table: "Objectives",
                column: "EmployeeCode");
        }
    }
}
