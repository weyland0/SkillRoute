using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SkillRoute.Api.Modules.LearningDesigner.Migrations
{
    /// <inheritdoc />
    public partial class InitialLearningDesigner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "designer");

            migrationBuilder.CreateTable(
                name: "programs",
                schema: "designer",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: false),
                    LearningObjectives = table.Column<string[]>(type: "text[]", nullable: false),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    GenerationModel = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    GenerationKey = table.Column<Guid>(type: "uuid", nullable: true),
                    GenerationFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_programs", x => x.Id);
                    table.UniqueConstraint("AK_programs_OrganizationId_Id", x => new { x.OrganizationId, x.Id });
                    table.CheckConstraint("ck_programs_publication", "(\"Status\" = 'Draft' AND \"PublishedAtUtc\" IS NULL AND \"ReviewedByUserId\" IS NULL) OR (\"Status\" = 'Published' AND \"PublishedAtUtc\" IS NOT NULL AND \"ReviewedByUserId\" IS NOT NULL)");
                    table.CheckConstraint("ck_programs_revision", "\"Revision\" > 0");
                    table.ForeignKey(
                        name: "FK_programs_users_OrganizationId_CreatedByUserId",
                        columns: x => new { x.OrganizationId, x.CreatedByUserId },
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_programs_users_OrganizationId_ReviewedByUserId",
                        columns: x => new { x.OrganizationId, x.ReviewedByUserId },
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lessons",
                schema: "designer",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Content = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lessons", x => x.Id);
                    table.CheckConstraint("ck_lessons_order", "\"SortOrder\" BETWEEN 1 AND 4");
                    table.ForeignKey(
                        name: "FK_lessons_programs_ProgramId",
                        column: x => x.ProgramId,
                        principalSchema: "designer",
                        principalTable: "programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "program_sources",
                schema: "designer",
                columns: table => new
                {
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_program_sources", x => new { x.ProgramId, x.DocumentId });
                    table.ForeignKey(
                        name: "FK_program_sources_programs_ProgramId",
                        column: x => x.ProgramId,
                        principalSchema: "designer",
                        principalTable: "programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "questions",
                schema: "designer",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(700)", maxLength: 700, nullable: false),
                    Options = table.Column<string[]>(type: "text[]", nullable: false),
                    CorrectOptionIndex = table.Column<int>(type: "integer", nullable: false),
                    Explanation = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_questions", x => x.Id);
                    table.CheckConstraint("ck_questions_answer", "cardinality(\"Options\") BETWEEN 2 AND 5 AND \"CorrectOptionIndex\" >= 0 AND \"CorrectOptionIndex\" < cardinality(\"Options\")");
                    table.CheckConstraint("ck_questions_order", "\"SortOrder\" BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_questions_lessons_LessonId",
                        column: x => x.LessonId,
                        principalSchema: "designer",
                        principalTable: "lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_lessons_ProgramId_SortOrder",
                schema: "designer",
                table: "lessons",
                columns: new[] { "ProgramId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_programs_OrganizationId_CreatedAtUtc_Id",
                schema: "designer",
                table: "programs",
                columns: new[] { "OrganizationId", "CreatedAtUtc", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_programs_OrganizationId_CreatedByUserId_GenerationKey",
                schema: "designer",
                table: "programs",
                columns: new[] { "OrganizationId", "CreatedByUserId", "GenerationKey" },
                unique: true,
                filter: "\"GenerationKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_programs_OrganizationId_ReviewedByUserId",
                schema: "designer",
                table: "programs",
                columns: new[] { "OrganizationId", "ReviewedByUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_questions_LessonId_SortOrder",
                schema: "designer",
                table: "questions",
                columns: new[] { "LessonId", "SortOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "program_sources",
                schema: "designer");

            migrationBuilder.DropTable(
                name: "questions",
                schema: "designer");

            migrationBuilder.DropTable(
                name: "lessons",
                schema: "designer");

            migrationBuilder.DropTable(
                name: "programs",
                schema: "designer");
        }
    }
}
