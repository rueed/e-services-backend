using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddBrowserSessionGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BrowserSessionGroups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SecretHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrowserSessionGroups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BrowserGroupSessions",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BrowserGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrowserGroupSessions", x => x.SessionId);
                    table.ForeignKey(
                        name: "FK_BrowserGroupSessions_BrowserSessionGroups_BrowserGroupId",
                        column: x => x.BrowserGroupId,
                        principalTable: "BrowserSessionGroups",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BrowserGroupSessions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_BrowserGroupSessions_BrowserGroupId_ExpiresAt",
                table: "BrowserGroupSessions",
                columns: new[] { "BrowserGroupId", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BrowserGroupSessions_UserId",
                table: "BrowserGroupSessions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_BrowserSessionGroups_ExpiresAt",
                table: "BrowserSessionGroups",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_BrowserSessionGroups_SecretHash",
                table: "BrowserSessionGroups",
                column: "SecretHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrowserGroupSessions");

            migrationBuilder.DropTable(
                name: "BrowserSessionGroups");
        }
    }
}
