using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations;

public partial class RemoveLegacyRoleArchives : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM sys.sql_expression_dependencies
                WHERE referenced_entity_name IN ('LegacyUsersRoleArchive','LegacyRoleArchive')
                  AND ISNULL(referenced_schema_name,'dbo') = 'dbo')
                OR EXISTS (SELECT 1 FROM sys.foreign_keys
                    WHERE referenced_object_id IN (OBJECT_ID('dbo.LegacyUsersRoleArchive'), OBJECT_ID('dbo.LegacyRoleArchive'))
                      AND parent_object_id <> OBJECT_ID('dbo.LegacyUsersRoleArchive'))
                THROW 51050, 'Review dependencies before removing role archives.', 1;

            DROP TABLE IF EXISTS dbo.LegacyUsersRoleArchive;
            DROP TABLE IF EXISTS dbo.LegacyRoleArchive;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // SimplifyAdministrativeRoles.Down requires the original assignments.
        migrationBuilder.Sql("THROW 51051, 'Restore the pre-cleanup backup to recover the legacy role archives.', 1;");
    }
}
