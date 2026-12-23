using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SkillRoute.Api.Modules.LearningAndAssessment.Migrations
{
    /// <inheritdoc />
    public partial class InitialLearningCoach : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "learning");

            migrationBuilder.CreateTable(
                name: "assignments",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    LearningProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assignments", x => x.Id);
                    table.UniqueConstraint("AK_assignments_OrganizationId_Id", x => new { x.OrganizationId, x.Id });
                    table.ForeignKey(
                        name: "FK_assignments_programs_OrganizationId_LearningProgramId",
                        columns: x => new { x.OrganizationId, x.LearningProgramId },
                        principalSchema: "designer",
                        principalTable: "programs",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assignments_users_OrganizationId_AssignedByUserId",
                        columns: x => new { x.OrganizationId, x.AssignedByUserId },
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assignments_users_OrganizationId_EmployeeId",
                        columns: x => new { x.OrganizationId, x.EmployeeId },
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attempts",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: true),
                    AttemptNumber = table.Column<int>(type: "integer", nullable: false),
                    CorrectCount = table.Column<int>(type: "integer", nullable: false),
                    TotalCount = table.Column<int>(type: "integer", nullable: false),
                    SubmittedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AnswersJson = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attempts", x => x.Id);
                    table.CheckConstraint("ck_attempt_number", "\"AttemptNumber\" BETWEEN 1 AND 3 AND (\"LessonId\" IS NOT NULL OR \"AttemptNumber\" = 1)");
                    table.CheckConstraint("ck_attempt_score", "\"TotalCount\" > 0 AND \"CorrectCount\" BETWEEN 0 AND \"TotalCount\"");
                    table.ForeignKey(
                        name: "FK_attempts_assignments_OrganizationId_AssignmentId",
                        columns: x => new { x.OrganizationId, x.AssignmentId },
                        principalSchema: "learning",
                        principalTable: "assignments",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_attempts_lessons_LessonId",
                        column: x => x.LessonId,
                        principalSchema: "designer",
                        principalTable: "lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assignments_OrganizationId_AssignedAtUtc",
                schema: "learning",
                table: "assignments",
                columns: new[] { "OrganizationId", "AssignedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_assignments_OrganizationId_AssignedByUserId",
                schema: "learning",
                table: "assignments",
                columns: new[] { "OrganizationId", "AssignedByUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_assignments_OrganizationId_EmployeeId_LearningProgramId",
                schema: "learning",
                table: "assignments",
                columns: new[] { "OrganizationId", "EmployeeId", "LearningProgramId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assignments_OrganizationId_LearningProgramId",
                schema: "learning",
                table: "assignments",
                columns: new[] { "OrganizationId", "LearningProgramId" });

            migrationBuilder.CreateIndex(
                name: "IX_attempts_AssignmentId",
                schema: "learning",
                table: "attempts",
                column: "AssignmentId",
                unique: true,
                filter: "\"LessonId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_attempts_AssignmentId_LessonId_AttemptNumber",
                schema: "learning",
                table: "attempts",
                columns: new[] { "AssignmentId", "LessonId", "AttemptNumber" },
                unique: true,
                filter: "\"LessonId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_attempts_LessonId",
                schema: "learning",
                table: "attempts",
                column: "LessonId");

            migrationBuilder.CreateIndex(
                name: "IX_attempts_OrganizationId_AssignmentId",
                schema: "learning",
                table: "attempts",
                columns: new[] { "OrganizationId", "AssignmentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attempts",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "assignments",
                schema: "learning");
        }
    }
}
