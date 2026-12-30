using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PerformanceApi.Migrations
{
    /// <inheritdoc />
    public partial class FoldAssessmentIntoEvaluation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssessmentItems");

            migrationBuilder.DropTable(
                name: "AssessmentNotices");

            migrationBuilder.DropTable(
                name: "Assessments");

            migrationBuilder.AddColumn<bool>(
                name: "SelfRatingMissed",
                table: "Objectives",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "EvaluationNotices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PerformanceYearId = table.Column<int>(type: "int", nullable: false),
                    EmployeeCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EvaluationNotices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EvaluationNotices_PerformanceYears_PerformanceYearId",
                        column: x => x.PerformanceYearId,
                        principalTable: "PerformanceYears",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EvaluationNotices_PerformanceYearId_EmployeeCode_Kind",
                table: "EvaluationNotices",
                columns: new[] { "PerformanceYearId", "EmployeeCode", "Kind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EvaluationNotices");

            migrationBuilder.DropColumn(
                name: "SelfRatingMissed",
                table: "Objectives");

            migrationBuilder.CreateTable(
                name: "AssessmentNotices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PerformanceYearId = table.Column<int>(type: "int", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentNotices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssessmentNotices_PerformanceYears_PerformanceYearId",
                        column: x => x.PerformanceYearId,
                        principalTable: "PerformanceYears",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Assessments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ManagerCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PerformanceYearId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ManagerSubmittedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SelfSubmittedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Assessments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Assessments_PerformanceYears_PerformanceYearId",
                        column: x => x.PerformanceYearId,
                        principalTable: "PerformanceYears",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Assessments_Users_EmployeeCode",
                        column: x => x.EmployeeCode,
                        principalTable: "Users",
                        principalColumn: "EmployeeCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Assessments_Users_ManagerCode",
                        column: x => x.ManagerCode,
                        principalTable: "Users",
                        principalColumn: "EmployeeCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AssessmentItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AssessmentId = table.Column<int>(type: "int", nullable: false),
                    ObjectiveId = table.Column<int>(type: "int", nullable: false),
                    ManagerComment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ManagerRating = table.Column<int>(type: "int", nullable: true),
                    SelfComment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SelfRating = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentItems", x => x.Id);
                    table.CheckConstraint("CK_AssessmentItems_ManagerRating", "[ManagerRating] IS NULL OR [ManagerRating] BETWEEN 1 AND 5");
                    table.CheckConstraint("CK_AssessmentItems_SelfRating", "[SelfRating] IS NULL OR [SelfRating] BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_AssessmentItems_Assessments_AssessmentId",
                        column: x => x.AssessmentId,
                        principalTable: "Assessments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AssessmentItems_Objectives_ObjectiveId",
                        column: x => x.ObjectiveId,
                        principalTable: "Objectives",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssessmentItems_AssessmentId_ObjectiveId",
                table: "AssessmentItems",
                columns: new[] { "AssessmentId", "ObjectiveId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssessmentItems_ObjectiveId",
                table: "AssessmentItems",
                column: "ObjectiveId");

            migrationBuilder.CreateIndex(
                name: "IX_AssessmentNotices_PerformanceYearId_EmployeeCode_Kind",
                table: "AssessmentNotices",
                columns: new[] { "PerformanceYearId", "EmployeeCode", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Assessments_EmployeeCode_PerformanceYearId",
                table: "Assessments",
                columns: new[] { "EmployeeCode", "PerformanceYearId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Assessments_ManagerCode",
                table: "Assessments",
                column: "ManagerCode");

            migrationBuilder.CreateIndex(
                name: "IX_Assessments_PerformanceYearId",
                table: "Assessments",
                column: "PerformanceYearId");
        }
    }
}
