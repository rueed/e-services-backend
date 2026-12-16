using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations;

public partial class AddAdministrativeRolePermissions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "RoleName",
            table: "Role",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: false,
            collation: "Latin1_General_100_CI_AS",
            oldClrType: typeof(string),
            oldType: "nvarchar(50)",
            oldMaxLength: 50);

        migrationBuilder.AddColumn<int>(
            name: "Permissions",
            table: "Role",
            type: "int",
            nullable: true);

        // These tables were already in the model and may have been provisioned separately.
        migrationBuilder.Sql("""
            IF OBJECT_ID(N'dbo.PasswordSetupTokens', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.PasswordSetupTokens (
                    Id int IDENTITY NOT NULL CONSTRAINT PK_PasswordSetupTokens PRIMARY KEY,
                    UserId int NOT NULL,
                    OtpHash nvarchar(max) NOT NULL,
                    ExpiresAt datetime2 NOT NULL,
                    AttemptCount int NOT NULL,
                    IsVerified bit NOT NULL,
                    CreatedAt datetime2 NOT NULL,
                    VerifiedAt datetime2 NULL,
                    ConsumedAt datetime2 NULL,
                    CONSTRAINT FK_PasswordSetupTokens_Users_UserId FOREIGN KEY (UserId) REFERENCES dbo.Users(Id)
                );
                CREATE INDEX IX_PasswordSetupTokens_UserId ON dbo.PasswordSetupTokens(UserId);
            END;

            IF OBJECT_ID(N'dbo.ServiceCatalog', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.ServiceCatalog (
                    Name nvarchar(100) COLLATE Latin1_General_100_CI_AS NOT NULL
                        CONSTRAINT PK_ServiceCatalog PRIMARY KEY
                );
            END;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Keep tables that may predate this migration and contain existing data.
        migrationBuilder.DropColumn(name: "Permissions", table: "Role");

        migrationBuilder.AlterColumn<string>(
            name: "RoleName",
            table: "Role",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(50)",
            oldMaxLength: 50,
            oldCollation: "Latin1_General_100_CI_AS");
    }
}
