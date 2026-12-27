using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddOvertimePeriods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OvertimePeriods",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DepartmentId = table.Column<int>(type: "int", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AllocatedMinutes = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OvertimePeriods", x => x.Id);
                    table.CheckConstraint("CK_OvertimePeriods_AllocatedMinutes", "[AllocatedMinutes] >= 0");
                    table.CheckConstraint("CK_OvertimePeriods_Dates", "[EndDate] >= [StartDate]");
                    table.ForeignKey(
                        name: "FK_OvertimePeriods_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OvertimePeriods_Users_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OvertimePeriodEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OvertimeRequestId = table.Column<int>(type: "int", nullable: false),
                    OvertimePeriodId = table.Column<int>(type: "int", nullable: false),
                    WorkedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OvertimePeriodEntries", x => x.Id);
                    table.CheckConstraint("CK_OvertimePeriodEntries_Minutes", "[Minutes] > 0 AND [Minutes] <= 1440");
                    table.ForeignKey(
                        name: "FK_OvertimePeriodEntries_OvertimePeriods_OvertimePeriodId",
                        column: x => x.OvertimePeriodId,
                        principalTable: "OvertimePeriods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OvertimePeriodEntries_OvertimeRequests_OvertimeRequestId",
                        column: x => x.OvertimeRequestId,
                        principalTable: "OvertimeRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OvertimePeriodEntries_OvertimePeriodId",
                table: "OvertimePeriodEntries",
                column: "OvertimePeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_OvertimePeriodEntries_OvertimeRequestId_WorkedDate",
                table: "OvertimePeriodEntries",
                columns: new[] { "OvertimeRequestId", "WorkedDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OvertimePeriods_CreatedBy",
                table: "OvertimePeriods",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_OvertimePeriods_DepartmentId_StartDate_EndDate",
                table: "OvertimePeriods",
                columns: new[] { "DepartmentId", "StartDate", "EndDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OvertimePeriodEntries");

            migrationBuilder.DropTable(
                name: "OvertimePeriods");
        }
    }
}
