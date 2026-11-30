using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddObjectiveEvaluation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ManagerComment",
                table: "Objectives",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ManagerCommentedAt",
                table: "Objectives",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SelfEvaluatedAt",
                table: "Objectives",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SelfEvaluation",
                table: "Objectives",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManagerComment",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "ManagerCommentedAt",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "SelfEvaluatedAt",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "SelfEvaluation",
                table: "Objectives");
        }
    }
}
