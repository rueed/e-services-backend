using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class LinkHistoryEntriesToObjectives : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_HistoryEntries_ObjectiveId",
                table: "HistoryEntries",
                column: "ObjectiveId");

            migrationBuilder.AddForeignKey(
                name: "FK_HistoryEntries_Objectives_ObjectiveId",
                table: "HistoryEntries",
                column: "ObjectiveId",
                principalTable: "Objectives",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HistoryEntries_Objectives_ObjectiveId",
                table: "HistoryEntries");

            migrationBuilder.DropIndex(
                name: "IX_HistoryEntries_ObjectiveId",
                table: "HistoryEntries");
        }
    }
}
