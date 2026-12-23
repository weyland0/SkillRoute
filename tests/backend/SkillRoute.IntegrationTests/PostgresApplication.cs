using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SkillRoute.Api.Modules.SalesSimulator;
using SkillRoute.Api.Modules.LearningAndAssessment;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.KnowledgeBase;
using SkillRoute.Api.Modules.LearningDesigner;

namespace SkillRoute.IntegrationTests;

internal sealed class PostgresFactAttribute : FactAttribute
{
    internal const string ConnectionVariable = "SKILLROUTE_TEST_CONNECTION";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)))
        {
            Skip = "Set SKILLROUTE_TEST_CONNECTION to the separate local skillroute_test database.";
        }
    }
}

public sealed class PostgresApplication : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly string? TestConnection =
        Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionVariable);
    internal string StoragePath { get; } = Path.Combine(Path.GetTempPath(), $"skillroute-knowledge-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var database = new NpgsqlConnectionStringBuilder(TestConnection);
        if (database.Database != "skillroute_test" ||
            database.Host is not ("localhost" or "127.0.0.1" or "::1"))
        {
            throw new InvalidOperationException("Integration tests may only connect to a local skillroute_test database.");
        }

        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:SkillRoute", database.ConnectionString);
        builder.UseSetting("Authentication:RequestsPerMinute", "1000");
        builder.UseSetting("KnowledgeBase:StoragePath", StoragePath);
        builder.UseSetting("KnowledgeBase:MaxDocumentsPerOrganization", "2");
        builder.UseSetting("KnowledgeBase:MaxTextCharacters", "8000");
        builder.UseSetting("KnowledgeBase:MaxExpandedBytes", "32768");
        builder.UseSetting("KnowledgeBase:PreviewCharacters", "80");
        builder.UseSetting("KnowledgeBase:MaxFileBytes", "4096");
        builder.UseSetting("Ai:Provider", "Fake");
        builder.ConfigureServices(services =>
            services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(StoragePath, "session-keys"))));
    }

    public async Task InitializeAsync()
    {
        if (!string.IsNullOrWhiteSpace(TestConnection))
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<KnowledgeDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<LearningDesignerDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<LearningDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<SimulatorDbContext>().Database.MigrateAsync();
        }
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        if (Directory.Exists(StoragePath)) Directory.Delete(StoragePath, recursive: true);
    }

    internal HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true
    });
}
