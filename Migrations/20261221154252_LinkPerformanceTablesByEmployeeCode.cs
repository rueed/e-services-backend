using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class LinkPerformanceTablesByEmployeeCode : Migration
    {
        // Objectives, Evaluations and HistoryEntries used to point at people by Users.Id.
        // They now use Users.EmployeeCode, like UsersRole and ServicesPermission, as real
        // foreign keys. The data is carried over: the new columns are filled from Users
        // before the old ones are dropped, and Down does the reverse.
        private static readonly (string Table, string OldColumn, string NewColumn, bool Required)[] Links =
        [
            ("Objectives", "UserId", "EmployeeCode", true),
            ("Objectives", "ReviewedByUserId", "ReviewedByEmployeeCode", false),
            ("Evaluations", "UserId", "EmployeeCode", true),
            ("Evaluations", "ManagerId", "ManagerCode", true),
            ("HistoryEntries", "UserId", "EmployeeCode", true),
            ("HistoryEntries", "ActorUserId", "ActorEmployeeCode", true),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, oldColumn, newColumn, required) in Links)
            {
                // 1. add the code column (nullable for now) and fill it from Users
                migrationBuilder.AddColumn<string>(
                    name: newColumn, table: table, type: "nvarchar(50)", maxLength: 50, nullable: true);
                migrationBuilder.Sql($"""
                    UPDATE t SET t.[{newColumn}] = u.[EmployeeCode]
                    FROM [{table}] t JOIN [Users] u ON u.[Id] = t.[{oldColumn}];
                    """);

                // 2. stop if a row could not be matched (an id with no user): nothing is lost
                migrationBuilder.Sql($"""
                    IF EXISTS (SELECT 1 FROM [{table}] WHERE [{oldColumn}] IS NOT NULL AND [{newColumn}] IS NULL)
                        THROW 50001, '{table}.{oldColumn} has ids with no matching user; fix them before this migration.', 1;
                    """);

                if (required)
                    migrationBuilder.AlterColumn<string>(
                        name: newColumn, table: table, type: "nvarchar(50)", maxLength: 50, nullable: false,
                        oldClrType: typeof(string), oldType: "nvarchar(50)", oldMaxLength: 50, oldNullable: true);

                // 3. the old id column goes
                migrationBuilder.DropColumn(name: oldColumn, table: table);

                // 4. index + real foreign key to Users.EmployeeCode (Restrict: no cascade paths)
                migrationBuilder.CreateIndex(name: $"IX_{table}_{newColumn}", table: table, column: newColumn);
                migrationBuilder.AddForeignKey(
                    name: $"FK_{table}_Users_{newColumn}", table: table, column: newColumn,
                    principalTable: "Users", principalColumn: "EmployeeCode",
                    onDelete: ReferentialAction.Restrict);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, oldColumn, newColumn, required) in Links)
            {
                migrationBuilder.DropForeignKey(name: $"FK_{table}_Users_{newColumn}", table: table);
                migrationBuilder.DropIndex(name: $"IX_{table}_{newColumn}", table: table);

                migrationBuilder.AddColumn<int>(name: oldColumn, table: table, type: "int", nullable: true);
                migrationBuilder.Sql($"""
                    UPDATE t SET t.[{oldColumn}] = u.[Id]
                    FROM [{table}] t JOIN [Users] u ON u.[EmployeeCode] = t.[{newColumn}];
                    """);
                if (required)
                    migrationBuilder.AlterColumn<int>(
                        name: oldColumn, table: table, type: "int", nullable: false,
                        oldClrType: typeof(int), oldType: "int", oldNullable: true);

                migrationBuilder.DropColumn(name: newColumn, table: table);
            }
        }
    }
}
