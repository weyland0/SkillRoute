using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SkillRoute.Api.Modules.SalesSimulator.Migrations
{
    /// <inheritdoc />
    public partial class InitialSalesSimulator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "simulator");

            migrationBuilder.CreateTable(
                name: "scenarios",
                schema: "simulator",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    EmployeeGoal = table.Column<string>(type: "character varying(800)", maxLength: 800, nullable: false),
                    CustomerRole = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    Situation = table.Column<string>(type: "character varying(1200)", maxLength: 1200, nullable: false),
                    CustomerBehavior = table.Column<string>(type: "character varying(800)", maxLength: 800, nullable: false),
                    Objections = table.Column<string[]>(type: "text[]", nullable: false),
                    OpeningMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scenarios", x => x.Id);
                    table.UniqueConstraint("AK_scenarios_OrganizationId_Id", x => new { x.OrganizationId, x.Id });
                    table.CheckConstraint("ck_scenario_status", "\"Status\" IN ('draft','active','archived')");
                    table.ForeignKey(
                        name: "FK_scenarios_programs_OrganizationId_ProgramId",
                        columns: x => new { x.OrganizationId, x.ProgramId },
                        principalSchema: "designer",
                        principalTable: "programs",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                schema: "simulator",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScenarioId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    ScenarioSnapshot = table.Column<string>(type: "jsonb", nullable: false),
                    CourseContext = table.Column<string>(type: "text", nullable: false),
                    EvaluationStatus = table.Column<string>(type: "text", nullable: false),
                    EvaluationAttempts = table.Column<int>(type: "integer", nullable: false),
                    EvaluationError = table.Column<string>(type: "text", nullable: true),
                    RetryAfterUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sessions", x => x.Id);
                    table.UniqueConstraint("AK_sessions_OrganizationId_Id", x => new { x.OrganizationId, x.Id });
                    table.CheckConstraint("ck_evaluation_status", "\"EvaluationStatus\" IN ('notStarted','completed','failed')");
                    table.CheckConstraint("ck_session_status", "\"Status\" IN ('active','completed','abandoned')");
                    table.ForeignKey(
                        name: "FK_sessions_assignments_OrganizationId_AssignmentId",
                        columns: x => new { x.OrganizationId, x.AssignmentId },
                        principalSchema: "learning",
                        principalTable: "assignments",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sessions_programs_OrganizationId_ProgramId",
                        columns: x => new { x.OrganizationId, x.ProgramId },
                        principalSchema: "designer",
                        principalTable: "programs",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sessions_scenarios_OrganizationId_ScenarioId",
                        columns: x => new { x.OrganizationId, x.ScenarioId },
                        principalSchema: "simulator",
                        principalTable: "scenarios",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sessions_users_OrganizationId_EmployeeId",
                        columns: x => new { x.OrganizationId, x.EmployeeId },
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "evaluations",
                schema: "simulator",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ModelName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Provider = table.Column<string>(type: "text", nullable: false),
                    TotalScore = table.Column<int>(type: "integer", nullable: false),
                    ScorePercent = table.Column<int>(type: "integer", nullable: false),
                    ResultJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluations", x => x.Id);
                    table.CheckConstraint("ck_evaluation_score", "\"TotalScore\" BETWEEN 0 AND 25 AND \"ScorePercent\" = \"TotalScore\" * 4");
                    table.ForeignKey(
                        name: "FK_evaluations_sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "simulator",
                        principalTable: "sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "messages",
                schema: "simulator",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SequenceNumber = table.Column<int>(type: "integer", nullable: false),
                    Role = table.Column<string>(type: "text", nullable: false),
                    Content = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    ClientMessageId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_messages", x => x.Id);
                    table.CheckConstraint("ck_message_role", "\"Role\" IN ('employee','customer')");
                    table.CheckConstraint("ck_message_sequence", "\"SequenceNumber\" > 0");
                    table.ForeignKey(
                        name: "FK_messages_sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "simulator",
                        principalTable: "sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_evaluations_SessionId",
                schema: "simulator",
                table: "evaluations",
                column: "SessionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_messages_SessionId_ClientMessageId",
                schema: "simulator",
                table: "messages",
                columns: new[] { "SessionId", "ClientMessageId" },
                unique: true,
                filter: "\"ClientMessageId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_messages_SessionId_SequenceNumber",
                schema: "simulator",
                table: "messages",
                columns: new[] { "SessionId", "SequenceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_scenarios_OrganizationId_ProgramId_Status",
                schema: "simulator",
                table: "scenarios",
                columns: new[] { "OrganizationId", "ProgramId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_sessions_OrganizationId_AssignmentId_ScenarioId",
                schema: "simulator",
                table: "sessions",
                columns: new[] { "OrganizationId", "AssignmentId", "ScenarioId" });

            migrationBuilder.CreateIndex(
                name: "IX_sessions_OrganizationId_EmployeeId_ScenarioId",
                schema: "simulator",
                table: "sessions",
                columns: new[] { "OrganizationId", "EmployeeId", "ScenarioId" },
                unique: true,
                filter: "\"Status\" = 'active'");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_OrganizationId_EmployeeId_StartRequestId",
                schema: "simulator",
                table: "sessions",
                columns: new[] { "OrganizationId", "EmployeeId", "StartRequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sessions_OrganizationId_ProgramId",
                schema: "simulator",
                table: "sessions",
                columns: new[] { "OrganizationId", "ProgramId" });

            migrationBuilder.CreateIndex(
                name: "IX_sessions_OrganizationId_ScenarioId",
                schema: "simulator",
                table: "sessions",
                columns: new[] { "OrganizationId", "ScenarioId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "evaluations",
                schema: "simulator");

            migrationBuilder.DropTable(
                name: "messages",
                schema: "simulator");

            migrationBuilder.DropTable(
                name: "sessions",
                schema: "simulator");

            migrationBuilder.DropTable(
                name: "scenarios",
                schema: "simulator");
        }
    }
}
