using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddObjectiveRating : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManagerComment",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "ManagerCommentedAt",
                table: "Objectives");

            migrationBuilder.AddColumn<bool>(
                name: "ManagerAccepted",
                table: "Objectives",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ManagerRating",
                table: "Objectives",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SelfRating",
                table: "Objectives",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManagerAccepted",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "ManagerRating",
                table: "Objectives");

            migrationBuilder.DropColumn(
                name: "SelfRating",
                table: "Objectives");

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
        }
    }
}
