using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    public partial class AddEmployeeRolesAndPermissions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "Users",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EmployeeCode",
                table: "Users",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ManagerCode",
                table: "Users",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManagerEmail",
                table: "Users",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManagerName",
                table: "Users",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Position",
                table: "Users",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql(@"
                UPDATE Users
                SET EmployeeCode = 'EMP' + CAST(Id AS VARCHAR(20)),
                    DisplayName = FullName,
                    Position = 'Employee';
            ");

            migrationBuilder.Sql(@"
                UPDATE employee
                SET
                    employee.ManagerCode = manager.EmployeeCode,
                    employee.ManagerName = manager.FullName,
                    employee.ManagerEmail = manager.Email
                FROM Users employee
                INNER JOIN Users manager
                    ON employee.ManagerId = manager.Id;
            ");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Users_EmployeeCode",
                table: "Users",
                column: "EmployeeCode");

            migrationBuilder.CreateTable(
                name: "Role",
                columns: table => new
                {
                    RoleId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RoleName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Role", x => x.RoleId);
                });

            migrationBuilder.CreateTable(
                name: "ServicesPermission",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Service = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsAllowed = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServicesPermission", x => x.Id);

                    table.ForeignKey(
                        name: "FK_ServicesPermission_Users_EmployeeCode",
                        column: x => x.EmployeeCode,
                        principalTable: "Users",
                        principalColumn: "EmployeeCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UsersRole",
                columns: table => new
                {
                    EmployeeCode = table.Column<string>(type: "nvarchar(50)", nullable: false),
                    RoleId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_UsersRole",
                        x => new { x.EmployeeCode, x.RoleId });

                    table.ForeignKey(
                        name: "FK_UsersRole_Role_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Role",
                        principalColumn: "RoleId",
                        onDelete: ReferentialAction.Restrict);

                    table.ForeignKey(
                        name: "FK_UsersRole_Users_EmployeeCode",
                        column: x => x.EmployeeCode,
                        principalTable: "Users",
                        principalColumn: "EmployeeCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Role",
                columns: new[] { "RoleId", "RoleName" },
                values: new object[] { 1, "Admin" });

            migrationBuilder.Sql(@"
                INSERT INTO UsersRole (EmployeeCode, RoleId)
                SELECT EmployeeCode, 1
                FROM Users
                WHERE Role = 'Admin';
            ");

            migrationBuilder.CreateIndex(
                name: "IX_Users_ManagerCode",
                table: "Users",
                column: "ManagerCode");

            migrationBuilder.CreateIndex(
                name: "IX_Role_RoleName",
                table: "Role",
                column: "RoleName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServicesPermission_EmployeeCode_Service",
                table: "ServicesPermission",
                columns: new[] { "EmployeeCode", "Service" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UsersRole_RoleId",
                table: "UsersRole",
                column: "RoleId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Users_ManagerCode",
                table: "Users",
                column: "ManagerCode",
                principalTable: "Users",
                principalColumn: "EmployeeCode",
                onDelete: ReferentialAction.Restrict);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Users_ManagerCode",
                table: "Users");

            migrationBuilder.DropTable(
                name: "ServicesPermission");

            migrationBuilder.DropTable(
                name: "UsersRole");

            migrationBuilder.DropTable(
                name: "Role");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Users_EmployeeCode",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_ManagerCode",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "EmployeeCode",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ManagerCode",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ManagerEmail",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ManagerName",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Position",
                table: "Users");
        }
    }
}