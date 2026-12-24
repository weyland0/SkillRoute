using Microsoft.EntityFrameworkCore;

namespace SkillRoute.Api.Modules.LearningDesigner;

internal enum ProgramStatus { Draft, Published }

internal sealed class LearningProgram
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string[] LearningObjectives { get; set; } = [];
    public ProgramStatus Status { get; set; }
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public required string GenerationModel { get; set; }
    public Guid? GenerationKey { get; set; }
    public string? GenerationFingerprint { get; set; }
    public List<LearningLesson> Lessons { get; } = [];
    public List<LearningSource> Sources { get; } = [];
}

internal sealed class LearningLesson
{
    public Guid Id { get; set; }
    public Guid ProgramId { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public int SortOrder { get; set; }
    public List<LearningQuestion> Questions { get; } = [];
}

internal sealed class LearningQuestion
{
    public Guid Id { get; set; }
    public Guid LessonId { get; set; }
    public string Text { get; set; } = "";
    public string[] Options { get; set; } = [];
    public int CorrectOptionIndex { get; set; }
    public string Explanation { get; set; } = "";
    public int SortOrder { get; set; }
}

internal sealed class LearningSource
{
    public Guid ProgramId { get; set; }
    public Guid DocumentId { get; set; }
    public required string FileName { get; set; }
    public int SortOrder { get; set; }
}

internal sealed class DesignerAuthorKey
{
    public Guid OrganizationId { get; set; }
    public Guid Id { get; set; }
}

internal sealed class LearningDesignerDbContext(DbContextOptions<LearningDesignerDbContext> options) : DbContext(options)
{
    public DbSet<LearningProgram> Programs => Set<LearningProgram>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("designer");
        builder.Entity<DesignerAuthorKey>(entity =>
        {
            entity.ToTable("users", "identity", table => table.ExcludeFromMigrations());
            entity.HasKey(author => new { author.OrganizationId, author.Id });
        });
        builder.Entity<LearningProgram>(entity =>
        {
            entity.ToTable("programs", table =>
            {
                table.HasCheckConstraint("ck_programs_publication",
                    """("Status" = 'Draft' AND "PublishedAtUtc" IS NULL AND "ReviewedByUserId" IS NULL) OR ("Status" = 'Published' AND "PublishedAtUtc" IS NOT NULL AND "ReviewedByUserId" IS NOT NULL)""");
                table.HasCheckConstraint("ck_programs_revision", "\"Revision\" > 0");
            });
            entity.HasAlternateKey(program => new { program.OrganizationId, program.Id });
            entity.Property(program => program.Title).HasMaxLength(160);
            entity.Property(program => program.Description).HasMaxLength(1500);
            entity.Property(program => program.GenerationModel).HasMaxLength(120);
            entity.Property(program => program.GenerationFingerprint).HasMaxLength(64);
            entity.Property(program => program.Status).HasConversion<string>().HasMaxLength(12);
            entity.Property(program => program.Revision).IsConcurrencyToken();
            entity.HasIndex(program => new { program.OrganizationId, program.CreatedAtUtc, program.Id })
                .IsDescending(false, true, true);
            entity.HasIndex(program => new { program.OrganizationId, program.CreatedByUserId, program.GenerationKey })
                .IsUnique().HasFilter("\"GenerationKey\" IS NOT NULL");
            entity.HasOne<DesignerAuthorKey>().WithMany()
                .HasForeignKey(program => new { program.OrganizationId, program.CreatedByUserId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<DesignerAuthorKey>().WithMany()
                .HasForeignKey(program => new { program.OrganizationId, program.ReviewedByUserId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(program => program.Lessons).WithOne().HasForeignKey(lesson => lesson.ProgramId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(program => program.Sources).WithOne().HasForeignKey(source => source.ProgramId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<LearningLesson>(entity =>
        {
            entity.ToTable("lessons", table => table.HasCheckConstraint("ck_lessons_order", "\"SortOrder\" BETWEEN 1 AND 4"));
            entity.Property(lesson => lesson.Title).HasMaxLength(160);
            entity.Property(lesson => lesson.Content).HasMaxLength(4000);
            entity.HasIndex(lesson => new { lesson.ProgramId, lesson.SortOrder });
            entity.HasMany(lesson => lesson.Questions).WithOne().HasForeignKey(question => question.LessonId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<LearningQuestion>(entity =>
        {
            entity.ToTable("questions", table =>
            {
                table.HasCheckConstraint("ck_questions_answer",
                    """cardinality("Options") BETWEEN 2 AND 5 AND "CorrectOptionIndex" >= 0 AND "CorrectOptionIndex" < cardinality("Options")""");
                table.HasCheckConstraint("ck_questions_order", "\"SortOrder\" BETWEEN 1 AND 3");
            });
            entity.Property(question => question.Text).HasMaxLength(700);
            entity.Property(question => question.Explanation).HasMaxLength(1000);
            entity.HasIndex(question => new { question.LessonId, question.SortOrder });
        });
        builder.Entity<LearningSource>(entity =>
        {
            entity.ToTable("program_sources");
            entity.HasKey(source => new { source.ProgramId, source.DocumentId });
            entity.Property(source => source.FileName).HasMaxLength(180);
        });
    }
}
