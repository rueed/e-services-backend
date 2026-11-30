using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TimeSheetSystem.Migrations
{
    public partial class AddProjectManagement : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Remove existing foreign keys

            migrationBuilder.DropForeignKey(
                name: "FK_TimesheetEntry_AvailableProjects_ProjectId",
                table: "TimesheetEntry");

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectAssignments_AvailableProjects_ProjectId",
                table: "ProjectAssignments");

            // 2. Remove existing primary key constraints

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectAssignments",
                table: "ProjectAssignments");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AvailableProjects",
                table: "AvailableProjects");

            // 3. Rename existing tables without deleting data

            migrationBuilder.RenameTable(
                name: "AvailableProjects",
                newName: "AvailableTasks");

            migrationBuilder.RenameTable(
                name: "ProjectAssignments",
                newName: "TaskAssignments");

            // 4. Rename existing foreign key columns

            migrationBuilder.RenameColumn(
                name: "ProjectId",
                table: "TaskAssignments",
                newName: "TaskId");

            migrationBuilder.RenameColumn(
                name: "ProjectId",
                table: "TimesheetEntry",
                newName: "TaskId");

            // 5. Rename existing indexes

            migrationBuilder.RenameIndex(
                name: "IX_TimesheetEntry_TimesheetId_ProjectId",
                table: "TimesheetEntry",
                newName: "IX_TimesheetEntry_TimesheetId_TaskId");

            migrationBuilder.RenameIndex(
                name: "IX_TimesheetEntry_ProjectId",
                table: "TimesheetEntry",
                newName: "IX_TimesheetEntry_TaskId");

            // 6. Restore primary keys with new names

            migrationBuilder.AddPrimaryKey(
                name: "PK_AvailableTasks",
                table: "AvailableTasks",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TaskAssignments",
                table: "TaskAssignments",
                columns: new[] { "TaskId", "EmployeeId" });

            // 7. Validate existing task names before reducing length

            migrationBuilder.Sql(@"
                IF EXISTS (
                    SELECT 1 FROM AvailableTasks
                    WHERE DATALENGTH(Name) > 400
                )
                BEGIN
                    THROW 50001,
                    'Existing task names exceed 200 characters.', 1;
                END
            ");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "AvailableTasks",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            // 8. Create the new Projects table

            migrationBuilder.CreateTable(
                name: "Projects",
                columns: table => new
                {
                    Id = table.Column<int>(
                        type: "int",
                        nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),

                    Name = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false),

                    Description = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: false),

                    TotalHours = table.Column<decimal>(
                        type: "decimal(18,2)",
                        precision: 18,
                        scale: 2,
                        nullable: false),

                    CreatedBy = table.Column<int>(
                        type: "int",
                        nullable: false),

                    CreatedAt = table.Column<DateTime>(
                        type: "datetime2",
                        nullable: false),

                    IsActive = table.Column<bool>(
                        type: "bit",
                        nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects", x => x.Id);
                });

            // 9. Connect existing tasks to the new Projects table

            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                table: "AvailableTasks",
                type: "int",
                nullable: true);

            // 10. Create ProjectManagerAssignments

            migrationBuilder.CreateTable(
                name: "ProjectManagerAssignments",
                columns: table => new
                {
                    ProjectId = table.Column<int>(
                        type: "int",
                        nullable: false),

                    ManagerId = table.Column<int>(
                        type: "int",
                        nullable: false),

                    AssignedBy = table.Column<int>(
                        type: "int",
                        nullable: false),

                    AssignedAt = table.Column<DateTime>(
                        type: "datetime2",
                        nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_ProjectManagerAssignments",
                        x => new { x.ProjectId, x.ManagerId });

                    table.ForeignKey(
                        name: "FK_ProjectManagerAssignments_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // 11. Create the new index

            migrationBuilder.CreateIndex(
                name: "IX_AvailableTasks_ProjectId",
                table: "AvailableTasks",
                column: "ProjectId");

            // 12. Connect tasks to projects

            migrationBuilder.AddForeignKey(
                name: "FK_AvailableTasks_Projects_ProjectId",
                table: "AvailableTasks",
                column: "ProjectId",
                principalTable: "Projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // 13. Restore employee assignment relationship

            migrationBuilder.AddForeignKey(
                name: "FK_TaskAssignments_AvailableTasks_TaskId",
                table: "TaskAssignments",
                column: "TaskId",
                principalTable: "AvailableTasks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // 14. Restore timesheet entry relationship

            migrationBuilder.AddForeignKey(
                name: "FK_TimesheetEntry_AvailableTasks_TaskId",
                table: "TimesheetEntry",
                column: "TaskId",
                principalTable: "AvailableTasks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Remove the new foreign keys

            migrationBuilder.DropForeignKey(
                name: "FK_TimesheetEntry_AvailableTasks_TaskId",
                table: "TimesheetEntry");

            migrationBuilder.DropForeignKey(
                name: "FK_TaskAssignments_AvailableTasks_TaskId",
                table: "TaskAssignments");

            migrationBuilder.DropForeignKey(
                name: "FK_AvailableTasks_Projects_ProjectId",
                table: "AvailableTasks");

            // Remove the new project management tables and relationship

            migrationBuilder.DropTable(
                name: "ProjectManagerAssignments");

            migrationBuilder.DropIndex(
                name: "IX_AvailableTasks_ProjectId",
                table: "AvailableTasks");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "AvailableTasks");

            migrationBuilder.DropTable(
                name: "Projects");

            // Remove primary key constraints

            migrationBuilder.DropPrimaryKey(
                name: "PK_TaskAssignments",
                table: "TaskAssignments");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AvailableTasks",
                table: "AvailableTasks");

            // Restore original column names

            migrationBuilder.RenameColumn(
                name: "TaskId",
                table: "TaskAssignments",
                newName: "ProjectId");

            migrationBuilder.RenameColumn(
                name: "TaskId",
                table: "TimesheetEntry",
                newName: "ProjectId");

            // Restore original index names

            migrationBuilder.RenameIndex(
                name: "IX_TimesheetEntry_TimesheetId_TaskId",
                table: "TimesheetEntry",
                newName: "IX_TimesheetEntry_TimesheetId_ProjectId");

            migrationBuilder.RenameIndex(
                name: "IX_TimesheetEntry_TaskId",
                table: "TimesheetEntry",
                newName: "IX_TimesheetEntry_ProjectId");

            // Restore original table names

            migrationBuilder.RenameTable(
                name: "AvailableTasks",
                newName: "AvailableProjects");

            migrationBuilder.RenameTable(
                name: "TaskAssignments",
                newName: "ProjectAssignments");

            // Restore original primary keys

            migrationBuilder.AddPrimaryKey(
                name: "PK_AvailableProjects",
                table: "AvailableProjects",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectAssignments",
                table: "ProjectAssignments",
                columns: new[] { "ProjectId", "EmployeeId" });

            // Restore original column type

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "AvailableProjects",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            // Restore original foreign keys

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectAssignments_AvailableProjects_ProjectId",
                table: "ProjectAssignments",
                column: "ProjectId",
                principalTable: "AvailableProjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TimesheetEntry_AvailableProjects_ProjectId",
                table: "TimesheetEntry",
                column: "ProjectId",
                principalTable: "AvailableProjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}