using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace SkillRoute.Api.Modules.KnowledgeBase;

internal sealed class KnowledgeOptions
{
    public string StoragePath { get; set; } = ".local/knowledge-base";
    public int MaxFileBytes { get; set; } = 10 * 1024 * 1024;
    public int MaxDocumentsPerOrganization { get; set; } = 50;
    public int MaxTextCharacters { get; set; } = 200_000;
    public int MaxPdfPages { get; set; } = 100;
    public int MaxArchiveEntries { get; set; } = 1_000;
    public long MaxExpandedBytes { get; set; } = 50 * 1024 * 1024;
    public int MaxProcessingSeconds { get; set; } = 45;
    public int MaxConcurrentUploads { get; set; } = 3;
    public int PreviewCharacters { get; set; } = 5_000;
}

internal static class KnowledgeModule
{
    internal const string UploadSlots = "knowledge-upload-slots";

    internal static void AddKnowledgeBase(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<KnowledgeOptions>().BindConfiguration("KnowledgeBase")
            .Validate(options => !string.IsNullOrWhiteSpace(options.StoragePath) &&
                options.MaxFileBytes is > 0 and <= 52_428_800 &&
                options.MaxDocumentsPerOrganization is > 0 and <= 1_000 &&
                options.MaxTextCharacters is > 0 and <= 1_000_000 &&
                options.MaxPdfPages is > 0 and <= 500 &&
                options.MaxArchiveEntries is > 0 and <= 2_000 &&
                options.MaxExpandedBytes is > 0 and <= 104_857_600 &&
                options.MaxProcessingSeconds is > 0 and <= 120 &&
                options.MaxConcurrentUploads is > 0 and <= 8 &&
                options.PreviewCharacters is > 0 and <= 20_000, "Invalid KnowledgeBase settings.")
            .ValidateOnStart();
        services.AddDbContext<KnowledgeDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("SkillRoute"),
                postgres => postgres.MigrationsHistoryTable("__SkillRouteKnowledgeMigrations")));
        services.AddSingleton<DocumentStorage>();
        services.AddSingleton<DocumentExtraction>();
        services.AddKeyedSingleton(UploadSlots, (provider, _) =>
        {
            var count = provider.GetRequiredService<IOptions<KnowledgeOptions>>().Value.MaxConcurrentUploads;
            return new SemaphoreSlim(count, count);
        });
        services.AddScoped<KnowledgeDocuments>();
        services.AddScoped<ReadyKnowledgeSources>();
        services.AddHostedService<KnowledgeMaintenance>();
    }
}
