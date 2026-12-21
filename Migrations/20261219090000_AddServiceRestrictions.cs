using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations;

public partial class AddServiceRestrictions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Restricted",
            schema: "dbo",
            table: "ServiceCatalog",
            type: "bit",
            nullable: false,
            defaultValue: true);

        // Preserve old built-in access as allowed selections while keeping every
        // existing allow/deny and custom-service permission row intact.
        migrationBuilder.Sql("""
            INSERT dbo.ServicesPermission (EmployeeCode, Service, IsAllowed)
            SELECT u.EmployeeCode, s.Name, 1
            FROM dbo.Users u
            CROSS JOIN dbo.ServiceCatalog s
            WHERE u.IsDeleted = 0
              AND s.Name IN (N'Performance', N'Timesheet')
              AND NOT EXISTS (
                  SELECT 1 FROM dbo.ServicesPermission p
                  WHERE p.EmployeeCode = u.EmployeeCode
                    AND p.Service COLLATE Latin1_General_100_CI_AS = s.Name);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Restricted", schema: "dbo", table: "ServiceCatalog");
        // Keep generated selections: they cannot be distinguished from later
        // administrator selections without risking deletion of real permission data.
    }
}
