using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations;

public partial class SimplifyAdministrativeRoles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF NOT EXISTS (
                SELECT 1 FROM dbo.[Role]
                WHERE RoleId = 1 AND RoleName COLLATE Latin1_General_100_BIN2 = N'Admin'
                    AND DATALENGTH(RoleName) = 10
            )
                THROW 51010, 'Expected the existing Admin role with RoleId 1.', 1;

            IF EXISTS (SELECT 1 FROM dbo.Users)
                AND NOT EXISTS (
                    SELECT 1 FROM dbo.Users AS employee
                    JOIN dbo.UsersRole AS assignment ON assignment.EmployeeCode = employee.EmployeeCode
                    JOIN dbo.[Role] AS role ON role.RoleId = assignment.RoleId
                    WHERE employee.EmployeeCode = N'EMP002' AND employee.IsActive = 1
                        AND NULLIF(LTRIM(RTRIM(employee.PasswordHash)), '') IS NOT NULL
                        AND role.RoleName IN (N'Admin', N'SuperAdmin')
                )
                THROW 51011, 'EMP002 must have an active, usable administrator account before conversion.', 1;

            CREATE TABLE dbo.LegacyRoleArchive (
                RoleId int NOT NULL PRIMARY KEY,
                RoleName nvarchar(50) COLLATE Latin1_General_100_CI_AS NOT NULL,
                Permissions int NULL
            );
            CREATE TABLE dbo.LegacyUsersRoleArchive (
                EmployeeCode nvarchar(50) NOT NULL,
                RoleId int NOT NULL,
                PRIMARY KEY (EmployeeCode, RoleId)
            );

            INSERT dbo.LegacyRoleArchive (RoleId, RoleName, Permissions)
            SELECT RoleId, RoleName, Permissions FROM dbo.[Role];

            INSERT dbo.LegacyUsersRoleArchive (EmployeeCode, RoleId)
            SELECT EmployeeCode, RoleId FROM dbo.UsersRole;

            IF EXISTS (SELECT 1 FROM dbo.Users WHERE EmployeeCode = N'EMP002')
                AND NOT EXISTS (SELECT 1 FROM dbo.UsersRole WHERE EmployeeCode = N'EMP002' AND RoleId = 1)
                INSERT dbo.UsersRole (EmployeeCode, RoleId) VALUES (N'EMP002', 1);

            UPDATE employee SET TokenVersion = TokenVersion + 1
            FROM dbo.Users AS employee
            WHERE EXISTS (
                SELECT 1 FROM dbo.LegacyUsersRoleArchive AS assignment
                WHERE assignment.EmployeeCode = employee.EmployeeCode
            );

            DELETE FROM dbo.UsersRole WHERE EmployeeCode <> N'EMP002' OR RoleId <> 1;
            DELETE FROM dbo.[Role] WHERE RoleId <> 1;
            """);

        migrationBuilder.DropColumn(name: "Permissions", table: "Role");
        migrationBuilder.AddCheckConstraint(
            name: "CK_Role_AdminOnly",
            table: "Role",
            sql: "[RoleId] = 1 AND [RoleName] COLLATE Latin1_General_100_BIN2 = N'Admin' AND DATALENGTH([RoleName]) = 10");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_Role_AdminOnly", table: "Role");
        migrationBuilder.AddColumn<int>(name: "Permissions", table: "Role", type: "int", nullable: true);

        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM dbo.UsersRole WHERE EmployeeCode <> N'EMP002' OR RoleId <> 1)
                THROW 51012, 'Admin assignments changed after conversion. Review before rollback.', 1;

            EXEC(N'
            UPDATE role SET Permissions = archive.Permissions
            FROM dbo.[Role] AS role
            JOIN dbo.LegacyRoleArchive AS archive ON archive.RoleId = role.RoleId;

            SET IDENTITY_INSERT dbo.[Role] ON;
            INSERT dbo.[Role] (RoleId, RoleName, Permissions)
            SELECT RoleId, RoleName, Permissions FROM dbo.LegacyRoleArchive WHERE RoleId <> 1;
            SET IDENTITY_INSERT dbo.[Role] OFF;
            ');

            UPDATE employee SET TokenVersion = TokenVersion + 1
            FROM dbo.Users AS employee
            WHERE EXISTS (
                SELECT 1 FROM dbo.LegacyUsersRoleArchive AS archive
                WHERE archive.EmployeeCode = employee.EmployeeCode
            ) OR EXISTS (
                SELECT 1 FROM dbo.UsersRole AS assignment
                WHERE assignment.EmployeeCode = employee.EmployeeCode
            );

            DELETE FROM dbo.UsersRole;
            INSERT dbo.UsersRole (EmployeeCode, RoleId)
            SELECT EmployeeCode, RoleId FROM dbo.LegacyUsersRoleArchive;

            DROP TABLE dbo.LegacyUsersRoleArchive;
            DROP TABLE dbo.LegacyRoleArchive;
            """);
    }
}
