using Microsoft.EntityFrameworkCore;

namespace SkillRoute.Api.Modules.KnowledgeBase;

internal enum DocumentStatus { Ready, Deleting }

internal sealed class KnowledgeDocument
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid UploadedByUserId { get; set; }
    public required string FileName { get; set; }
    public required string FileExtension { get; set; }
    public required string MediaType { get; set; }
    public long SizeBytes { get; set; }
    public Guid? UploadKey { get; set; }
    public string? UploadFingerprint { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
    public DocumentStatus Status { get; set; }
    public KnowledgeDocumentText? Text { get; set; }
}

internal sealed class KnowledgeDocumentText
{
    public Guid OrganizationId { get; set; }
    public Guid DocumentId { get; set; }
    public required string ExtractedText { get; set; }
    public int CharacterCount { get; set; }
}

internal sealed class KnowledgeOrganizationKey { public Guid Id { get; set; } }
internal sealed class KnowledgeUploaderKey
{
    public Guid OrganizationId { get; set; }
    public Guid Id { get; set; }
}

internal sealed class KnowledgeDbContext(DbContextOptions<KnowledgeDbContext> options) : DbContext(options)
{
    public DbSet<KnowledgeDocument> Documents => Set<KnowledgeDocument>();
    public DbSet<KnowledgeDocumentText> Texts => Set<KnowledgeDocumentText>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("knowledge");
        builder.Entity<KnowledgeOrganizationKey>(entity =>
        {
            entity.ToTable("organizations", "identity", table => table.ExcludeFromMigrations());
            entity.HasKey(key => key.Id);
        });
        builder.Entity<KnowledgeUploaderKey>(entity =>
        {
            entity.ToTable("users", "identity", table => table.ExcludeFromMigrations());
            entity.HasKey(key => new { key.OrganizationId, key.Id });
        });
        builder.Entity<KnowledgeDocument>(entity =>
        {
            entity.ToTable("documents", table =>
            {
                table.HasCheckConstraint("ck_documents_status", "\"Status\" IN ('Ready', 'Deleting')");
                table.HasCheckConstraint("ck_documents_size", "\"SizeBytes\" > 0");
            });
            entity.HasKey(document => document.Id);
            entity.HasAlternateKey(document => new { document.OrganizationId, document.Id });
            entity.Property(document => document.FileName).HasMaxLength(180);
            entity.Property(document => document.FileExtension).HasMaxLength(5);
            entity.Property(document => document.MediaType).HasMaxLength(100);
            entity.Property(document => document.UploadFingerprint).HasMaxLength(64);
            entity.Property(document => document.Status).HasConversion<string>().HasMaxLength(12);
            entity.HasOne<KnowledgeOrganizationKey>().WithMany().HasForeignKey(document => document.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<KnowledgeUploaderKey>().WithMany()
                .HasForeignKey(document => new { document.OrganizationId, document.UploadedByUserId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(document => new { document.OrganizationId, document.Status, document.CreatedAt, document.Id })
                .IsDescending(false, false, true, true);
            entity.HasIndex(document => new { document.OrganizationId, document.UploadedByUserId, document.UploadKey })
                .IsUnique().HasFilter("\"UploadKey\" IS NOT NULL");
        });
        builder.Entity<KnowledgeDocumentText>(entity =>
        {
            entity.ToTable("document_texts");
            entity.HasKey(text => new { text.OrganizationId, text.DocumentId });
            entity.HasOne<KnowledgeDocument>().WithOne(document => document.Text)
                .HasForeignKey<KnowledgeDocumentText>(text => new { text.OrganizationId, text.DocumentId })
                .HasPrincipalKey<KnowledgeDocument>(document => new { document.OrganizationId, document.Id })
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
