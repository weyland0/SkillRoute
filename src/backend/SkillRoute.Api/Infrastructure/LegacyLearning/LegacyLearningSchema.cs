using Microsoft.EntityFrameworkCore;
using SkillRoute.Api.Modules.LearningDesigner;
using SkillRoute.Api.Modules.LearningAndAssessment;
namespace SkillRoute.Api.Infrastructure.LegacyLearning;

// Schema-only: retained applied migrations and data, no learning application services/endpoints.
internal static class LegacyLearningSchema
{
    internal static void AddLegacyLearningSchema(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<LearningDesignerDbContext>(o => o.UseNpgsql(config.GetConnectionString("SkillRoute"), p => p.MigrationsHistoryTable("__SkillRouteDesignerMigrations")));
        services.AddDbContext<LearningDbContext>(o => o.UseNpgsql(config.GetConnectionString("SkillRoute"), p => p.MigrationsHistoryTable("__SkillRouteLearningMigrations")));
    }
}
