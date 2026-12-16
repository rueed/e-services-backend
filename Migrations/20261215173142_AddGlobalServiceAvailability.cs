using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class AddGlobalServiceAvailability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsEnabled",
                schema: "dbo",
                table: "ServiceCatalog",
                type: "bit",
                nullable: false,
                defaultValue: true);

            // Built-ins previously existed only in code. Preserve any pre-existing catalog rows.
            migrationBuilder.Sql("""
                INSERT dbo.ServiceCatalog (Name)
                SELECT s.Name FROM (VALUES (N'Performance'), (N'Timesheet')) AS s(Name)
                WHERE NOT EXISTS (SELECT 1 FROM dbo.ServiceCatalog c WHERE c.Name = s.Name);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep names because they may predate this migration.
            migrationBuilder.DropColumn(
                name: "IsEnabled",
                schema: "dbo",
                table: "ServiceCatalog");
        }
    }
}
