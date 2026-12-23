using Microsoft.EntityFrameworkCore;
namespace SkillRoute.Api.Modules.LearningAndAssessment;

internal sealed class LearningAssignment
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid LearningProgramId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid AssignedByUserId { get; set; }
    public DateTimeOffset AssignedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public List<LearningAttempt> Attempts { get; set; } = [];
}
// Null LessonId denotes the single diagnostic; answers are immutable, validated JSON snapshots.
internal sealed class LearningAttempt
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid? LessonId { get; set; }
    public int AttemptNumber { get; set; }
    public int CorrectCount { get; set; }
    public int TotalCount { get; set; }
    public DateTimeOffset SubmittedAtUtc { get; set; }
    public string AnswersJson { get; set; } = "[]";
}
internal sealed class UserReference { public Guid OrganizationId { get; set; } public Guid Id { get; set; } }
internal sealed class ProgramReference { public Guid OrganizationId { get; set; } public Guid Id { get; set; } }
internal sealed class LessonReference { public Guid Id { get; set; } }
internal sealed class LearningDbContext(DbContextOptions<LearningDbContext> options) : DbContext(options)
{
    public DbSet<LearningAssignment> Assignments => Set<LearningAssignment>();
    public DbSet<LearningAttempt> Attempts => Set<LearningAttempt>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema("learning");
        b.Entity<UserReference>(e => { e.ToTable("users", "identity", t => t.ExcludeFromMigrations()); e.HasKey(x => new { x.OrganizationId, x.Id }); });
        b.Entity<ProgramReference>(e => { e.ToTable("programs", "designer", t => t.ExcludeFromMigrations()); e.HasKey(x => new { x.OrganizationId, x.Id }); });
        b.Entity<LessonReference>(e => { e.ToTable("lessons", "designer", t => t.ExcludeFromMigrations()); e.HasKey(x => x.Id); });
        b.Entity<LearningAssignment>(e =>
        {
            e.ToTable("assignments");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.OrganizationId, x.Id });
            e.HasIndex(x => new { x.OrganizationId, x.EmployeeId, x.LearningProgramId }).IsUnique();
            e.HasIndex(x => new { x.OrganizationId, x.AssignedAtUtc });
            e.HasOne<UserReference>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.EmployeeId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<UserReference>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.AssignedByUserId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProgramReference>().WithMany().HasForeignKey(x => new { x.OrganizationId, Id = x.LearningProgramId }).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Attempts).WithOne().HasForeignKey(x => new { x.OrganizationId, x.AssignmentId }).HasPrincipalKey(x => new { x.OrganizationId, x.Id });
        });
        b.Entity<LearningAttempt>(e =>
        {
            e.ToTable("attempts", t => {
                t.HasCheckConstraint("ck_attempt_score", "\"TotalCount\" > 0 AND \"CorrectCount\" BETWEEN 0 AND \"TotalCount\"");
                t.HasCheckConstraint("ck_attempt_number", "\"AttemptNumber\" BETWEEN 1 AND 3 AND (\"LessonId\" IS NOT NULL OR \"AttemptNumber\" = 1)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.AnswersJson).HasColumnType("jsonb");
            e.HasIndex(x => new { x.AssignmentId, x.LessonId, x.AttemptNumber }).IsUnique().HasFilter("\"LessonId\" IS NOT NULL");
            e.HasIndex(x => x.AssignmentId).IsUnique().HasFilter("\"LessonId\" IS NULL");
            e.HasOne<LessonReference>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
