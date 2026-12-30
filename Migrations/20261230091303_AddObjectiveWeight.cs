using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddObjectiveWeight : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Weight",
                table: "Objectives",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Objectives_Weight",
                table: "Objectives",
                sql: "[Weight] IS NULL OR [Weight] BETWEEN 1 AND 100");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Objectives_Weight",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "Weight",
                table: "Objectives");
        }
    }
}
