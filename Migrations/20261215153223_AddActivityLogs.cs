using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddActivityLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActivityLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    EmployeeCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    EmployeeName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActivityType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ServiceName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Result = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AttemptedIdentifierMasked = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SessionVersion = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActivityLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ActivityLogs_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_ActivityType_ExpiresAt",
                table: "ActivityLogs",
                columns: new[] { "ActivityType", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_EmployeeCode_OccurredAt",
                table: "ActivityLogs",
                columns: new[] { "EmployeeCode", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_OccurredAt_Id",
                table: "ActivityLogs",
                columns: new[] { "OccurredAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_SessionId",
                table: "ActivityLogs",
                column: "SessionId",
                unique: true,
                filter: "[SessionId] IS NOT NULL AND [ActivityType] IN ('Session Expired','Session Revoked')");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_SessionId_ActivityType",
                table: "ActivityLogs",
                columns: new[] { "SessionId", "ActivityType" },
                unique: true,
                filter: "[SessionId] IS NOT NULL AND [ActivityType] IN ('Login Success','Logout')");

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_SessionId_OccurredAt",
                table: "ActivityLogs",
                columns: new[] { "SessionId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_UserId",
                table: "ActivityLogs",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActivityLogs");
        }
    }
}
