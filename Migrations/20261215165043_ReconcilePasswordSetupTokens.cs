using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations;

public partial class ReconcilePasswordSetupTokens : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- Earlier installations provisioned this table independently or during role setup.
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
            END;

            DECLARE @tokens int = OBJECT_ID(N'dbo.PasswordSetupTokens');
            IF EXISTS (
                SELECT * FROM (VALUES
                    ('Id','int',4,0,1), ('UserId','int',4,0,0), ('OtpHash','nvarchar',-1,0,0),
                    ('ExpiresAt','datetime2',8,0,0), ('AttemptCount','int',4,0,0), ('IsVerified','bit',1,0,0),
                    ('CreatedAt','datetime2',8,0,0), ('VerifiedAt','datetime2',8,1,0), ('ConsumedAt','datetime2',8,1,0)
                ) expected(col,typ,len,nullable,ident)
                EXCEPT
                SELECT name, TYPE_NAME(user_type_id), max_length, is_nullable, is_identity
                FROM sys.columns WHERE object_id = @tokens AND (TYPE_NAME(user_type_id) <> 'datetime2' OR scale = 7)
            )
                THROW 51052, 'Unexpected PasswordSetupTokens column definition.', 1;

            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @tokens AND is_primary_key = 1
                AND INDEX_COL('dbo.PasswordSetupTokens',index_id,1) = 'Id'
                AND INDEX_COL('dbo.PasswordSetupTokens',index_id,2) IS NULL)
                OR NOT EXISTS (SELECT 1 FROM sys.foreign_keys f JOIN sys.foreign_key_columns k ON k.constraint_object_id=f.object_id
                    WHERE f.parent_object_id=@tokens AND f.referenced_object_id=OBJECT_ID('dbo.Users')
                      AND COL_NAME(@tokens,k.parent_column_id)='UserId' AND COL_NAME(f.referenced_object_id,k.referenced_column_id)='Id'
                      AND f.delete_referential_action=0 AND f.update_referential_action=0 AND f.is_disabled=0 AND f.is_not_trusted=0)
                THROW 51053, 'Unexpected PasswordSetupTokens key or relationship.', 1;

            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=@tokens AND name='IX_PasswordSetupTokens_UserId')
                CREATE INDEX IX_PasswordSetupTokens_UserId ON dbo.PasswordSetupTokens(UserId);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=@tokens AND name='IX_PasswordSetupTokens_UserId'
                AND INDEX_COL('dbo.PasswordSetupTokens',index_id,1)='UserId'
                AND INDEX_COL('dbo.PasswordSetupTokens',index_id,2) IS NULL
                AND is_unique=0 AND is_disabled=0 AND has_filter=0)
                THROW 51054, 'Unexpected PasswordSetupTokens UserId index.', 1;

            IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id=@tokens AND name IN ('AttemptCount','IsVerified')
                AND default_object_id<>0 AND REPLACE(REPLACE(OBJECT_DEFINITION(default_object_id),'(',''),')','') <> '0')
                THROW 51055, 'Unexpected password setup default.', 1;
            IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id=@tokens AND name='AttemptCount' AND default_object_id=0)
                ALTER TABLE dbo.PasswordSetupTokens ADD DEFAULT (0) FOR AttemptCount;
            IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id=@tokens AND name='IsVerified' AND default_object_id=0)
                ALTER TABLE dbo.PasswordSetupTokens ADD DEFAULT (0) FOR IsVerified;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The table and defaults may predate this migration. Never remove setup records.
    }
}
