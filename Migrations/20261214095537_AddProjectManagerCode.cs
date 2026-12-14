using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectManagerCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProjectManagerCode",
                table: "Users",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_ProjectManagerCode",
                table: "Users",
                column: "ProjectManagerCode");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Users_ProjectManagerCode",
                table: "Users",
                column: "ProjectManagerCode",
                principalTable: "Users",
                principalColumn: "EmployeeCode",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Users_ProjectManagerCode",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_ProjectManagerCode",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ProjectManagerCode",
                table: "Users");
        }
    }
}
