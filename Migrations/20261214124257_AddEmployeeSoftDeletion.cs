using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeSoftDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "Users",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""
                EXEC(N'ALTER TABLE dbo.Users ADD CONSTRAINT CK_Users_DeletionState
                    CHECK ((IsDeleted = 0 AND DeletedAt IS NULL)
                        OR (IsDeleted = 1 AND IsActive = 0 AND DeletedAt IS NOT NULL));');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.Users WHERE IsDeleted = 1)
                    THROW 51040, 'Cannot remove soft-delete tracking while deleted employees exist.', 1;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_DeletionState",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "Users");
        }
    }
}
