using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SkillRoute.Api.Modules.SalesSimulator.Migrations
{
    /// <inheritdoc />
    public partial class IndependentNegotiationSimulator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_scenarios_programs_OrganizationId_ProgramId",
                schema: "simulator",
                table: "scenarios");

            migrationBuilder.DropForeignKey(
                name: "FK_sessions_assignments_OrganizationId_AssignmentId",
                schema: "simulator",
                table: "sessions");

            migrationBuilder.DropForeignKey(
                name: "FK_sessions_programs_OrganizationId_ProgramId",
                schema: "simulator",
                table: "sessions");

            migrationBuilder.DropIndex(
                name: "IX_sessions_OrganizationId_AssignmentId_ScenarioId",
                schema: "simulator",
                table: "sessions");

            migrationBuilder.DropIndex(
                name: "IX_sessions_OrganizationId_ProgramId",
                schema: "simulator",
                table: "sessions");

            migrationBuilder.DropIndex(
                name: "IX_scenarios_OrganizationId_ProgramId_Status",
                schema: "simulator",
                table: "scenarios");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProgramId",
                schema: "simulator",
                table: "sessions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "AssignmentId",
                schema: "simulator",
                table: "sessions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProgramId",
                schema: "simulator",
                table: "scenarios",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByUserId",
                schema: "simulator",
                table: "scenarios",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerNeeds",
                schema: "simulator",
                table: "scenarios",
                type: "character varying(800)",
                maxLength: 800,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpdatedAtUtc",
                schema: "simulator",
                table: "scenarios",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.CreateTable(
                name: "scenario_documents",
                schema: "simulator",
                columns: table => new
                {
                    ScenarioId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scenario_documents", x => new { x.ScenarioId, x.DocumentId });
                    table.ForeignKey(
                        name: "FK_scenario_documents_scenarios_OrganizationId_ScenarioId",
                        columns: x => new { x.OrganizationId, x.ScenarioId },
                        principalSchema: "simulator",
                        principalTable: "scenarios",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sessions_OrganizationId_EmployeeId_StartedAtUtc",
                schema: "simulator",
                table: "sessions",
                columns: new[] { "OrganizationId", "EmployeeId", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_scenarios_OrganizationId_CreatedByUserId",
                schema: "simulator",
                table: "scenarios",
                columns: new[] { "OrganizationId", "CreatedByUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_scenarios_OrganizationId_Status",
                schema: "simulator",
                table: "scenarios",
                columns: new[] { "OrganizationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_scenario_documents_OrganizationId_DocumentId",
                schema: "simulator",
                table: "scenario_documents",
                columns: new[] { "OrganizationId", "DocumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_scenario_documents_OrganizationId_ScenarioId",
                schema: "simulator",
                table: "scenario_documents",
                columns: new[] { "OrganizationId", "ScenarioId" });

            migrationBuilder.Sql("""
                UPDATE simulator.scenarios s SET "CreatedByUserId"=p."CreatedByUserId", "UpdatedAtUtc"=s."CreatedAtUtc", "CustomerNeeds"=s."Situation"
                FROM designer.programs p WHERE p."Id"=s."ProgramId" AND p."OrganizationId"=s."OrganizationId";
                INSERT INTO simulator.scenario_documents ("OrganizationId","ScenarioId","DocumentId","SortOrder")
                SELECT s."OrganizationId",s."Id",ps."DocumentId",ps."SortOrder"
                FROM simulator.scenarios s JOIN designer.program_sources ps ON ps."ProgramId"=s."ProgramId"
                JOIN knowledge.documents d ON d."Id"=ps."DocumentId" AND d."OrganizationId"=s."OrganizationId"
                WHERE d."Status"='Ready';
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_scenarios_users_OrganizationId_CreatedByUserId",
                schema: "simulator",
                table: "scenarios",
                columns: new[] { "OrganizationId", "CreatedByUserId" },
                principalSchema: "identity",
                principalTable: "users",
                principalColumns: new[] { "OrganizationId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        // Restoring NOT NULL course links would discard independent sessions; rollback is manual after backup.
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("Restore an approved backup instead of destructive rollback.");
    }
}
