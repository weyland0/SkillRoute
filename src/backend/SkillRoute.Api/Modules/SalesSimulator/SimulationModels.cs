using Microsoft.EntityFrameworkCore;
namespace SkillRoute.Api.Modules.SalesSimulator;

internal sealed class SimulationScenario
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid ProgramId { get; set; }
    public string Status { get; set; } = "draft";
    public int Version { get; set; } = 1;
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string EmployeeGoal { get; set; } = "";
    public string CustomerRole { get; set; } = "";
    public string Situation { get; set; } = "";
    public string CustomerBehavior { get; set; } = "";
    public string[] Objections { get; set; } = [];
    public string OpeningMessage { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}
internal sealed class SimulationSession
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid ScenarioId { get; set; }
    public Guid ProgramId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid StartRequestId { get; set; }
    public string Status { get; set; } = "active";
    public string ScenarioSnapshot { get; set; } = "{}";
    public string CourseContext { get; set; } = "";
    public string EvaluationStatus { get; set; } = "notStarted";
    public int EvaluationAttempts { get; set; }
    public string? EvaluationError { get; set; }
    public DateTimeOffset? RetryAfterUtc { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public List<SimulationMessage> Messages { get; set; } = [];
    public SimulationEvaluation? Evaluation { get; set; }
}
internal sealed class SimulationMessage
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public int SequenceNumber { get; set; }
    public string Role { get; set; } = "customer";
    public string Content { get; set; } = "";
    public Guid? ClientMessageId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
internal sealed class SimulationEvaluation
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public string ModelName { get; set; } = "";
    public string Provider { get; set; } = "";
    public int TotalScore { get; set; }
    public int ScorePercent { get; set; }
    public string ResultJson { get; set; } = "{}";
    public DateTimeOffset CreatedAtUtc { get; set; }
}
internal sealed class SimulatorUserKey { public Guid OrganizationId { get; set; } public Guid Id { get; set; } }
internal sealed class SimulatorProgramKey { public Guid OrganizationId { get; set; } public Guid Id { get; set; } }
internal sealed class SimulatorAssignmentKey { public Guid OrganizationId { get; set; } public Guid Id { get; set; } }
internal sealed class SimulatorDbContext(DbContextOptions<SimulatorDbContext> options) : DbContext(options)
{
    public DbSet<SimulationScenario> Scenarios => Set<SimulationScenario>();
    public DbSet<SimulationSession> Sessions => Set<SimulationSession>();
    public DbSet<SimulationMessage> Messages => Set<SimulationMessage>();
    public DbSet<SimulationEvaluation> Evaluations => Set<SimulationEvaluation>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema("simulator");
        b.Entity<SimulatorUserKey>(e => { e.ToTable("users", "identity", t => t.ExcludeFromMigrations()); e.HasKey(x => new { x.OrganizationId, x.Id }); });
        b.Entity<SimulatorProgramKey>(e => { e.ToTable("programs", "designer", t => t.ExcludeFromMigrations()); e.HasKey(x => new { x.OrganizationId, x.Id }); });
        b.Entity<SimulatorAssignmentKey>(e => { e.ToTable("assignments", "learning", t => t.ExcludeFromMigrations()); e.HasKey(x => new { x.OrganizationId, x.Id }); });
        b.Entity<SimulationScenario>(e => {
            e.ToTable("scenarios", t => t.HasCheckConstraint("ck_scenario_status", "\"Status\" IN ('draft','active','archived')"));
            e.HasAlternateKey(x => new { x.OrganizationId, x.Id });
            e.HasOne<SimulatorProgramKey>().WithMany().HasForeignKey(x => new { x.OrganizationId, Id = x.ProgramId }).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Title).HasMaxLength(160); e.Property(x => x.Description).HasMaxLength(600);
            e.Property(x => x.EmployeeGoal).HasMaxLength(800); e.Property(x => x.CustomerRole).HasMaxLength(400);
            e.Property(x => x.Situation).HasMaxLength(1200); e.Property(x => x.CustomerBehavior).HasMaxLength(800);
            e.Property(x => x.OpeningMessage).HasMaxLength(1000); e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.OrganizationId, x.ProgramId, x.Status });
        });
        b.Entity<SimulationSession>(e => {
            e.ToTable("sessions", t => {
                t.HasCheckConstraint("ck_session_status", "\"Status\" IN ('active','completed','abandoned')");
                t.HasCheckConstraint("ck_evaluation_status", "\"EvaluationStatus\" IN ('notStarted','completed','failed')");
            });
            e.HasAlternateKey(x => new { x.OrganizationId, x.Id });
            e.Property(x => x.ScenarioSnapshot).HasColumnType("jsonb");
            e.HasIndex(x => new { x.OrganizationId, x.EmployeeId, x.StartRequestId }).IsUnique();
            e.HasIndex(x => new { x.OrganizationId, x.EmployeeId, x.ScenarioId }).IsUnique().HasFilter("\"Status\" = 'active'");
            e.HasIndex(x => new { x.OrganizationId, x.AssignmentId, x.ScenarioId });
            e.HasOne<SimulatorAssignmentKey>().WithMany().HasForeignKey(x => new { x.OrganizationId, Id = x.AssignmentId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SimulatorUserKey>().WithMany().HasForeignKey(x => new { x.OrganizationId, Id = x.EmployeeId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SimulationScenario>().WithMany().HasForeignKey(x => new { x.OrganizationId, Id = x.ScenarioId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SimulatorProgramKey>().WithMany().HasForeignKey(x => new { x.OrganizationId, Id = x.ProgramId }).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Messages).WithOne().HasForeignKey(x => x.SessionId);
            e.HasOne(x => x.Evaluation).WithOne().HasForeignKey<SimulationEvaluation>(x => x.SessionId);
        });
        b.Entity<SimulationMessage>(e => {
            e.ToTable("messages", t => { t.HasCheckConstraint("ck_message_sequence", "\"SequenceNumber\" > 0"); t.HasCheckConstraint("ck_message_role", "\"Role\" IN ('employee','customer')"); });
            e.HasIndex(x => new { x.SessionId, x.SequenceNumber }).IsUnique();
            e.HasIndex(x => new { x.SessionId, x.ClientMessageId }).IsUnique().HasFilter("\"ClientMessageId\" IS NOT NULL");
            e.Property(x => x.Content).HasMaxLength(4000);
        });
        b.Entity<SimulationEvaluation>(e => {
            e.ToTable("evaluations", t => t.HasCheckConstraint("ck_evaluation_score", "\"TotalScore\" BETWEEN 0 AND 25 AND \"ScorePercent\" = \"TotalScore\" * 4"));
            e.Property(x => x.ResultJson).HasColumnType("jsonb"); e.Property(x => x.ModelName).HasMaxLength(120);
        });
    }
}
