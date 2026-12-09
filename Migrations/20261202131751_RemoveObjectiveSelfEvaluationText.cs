using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class RemoveObjectiveSelfEvaluationText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SelfEvaluatedAt",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "SelfEvaluation",
                table: "Objectives");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
    }
}
