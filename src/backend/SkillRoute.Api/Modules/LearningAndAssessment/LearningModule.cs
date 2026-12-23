using Microsoft.EntityFrameworkCore;
using SkillRoute.Api.Http;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
namespace SkillRoute.Api.Modules.LearningAndAssessment;

internal static class LearningModule
{
    internal static void AddLearningCoach(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<LearningDbContext>(o => o.UseNpgsql(configuration.GetConnectionString("SkillRoute"), p => p.MigrationsHistoryTable("__SkillRouteLearningMigrations")));
        services.AddScoped<LearningCoach>();
        services.AddScoped<LearningAssignmentReader>();
        services.AddScoped<LearningReportReader>();
        services.AddSingleton<ILearningRecommendationService, LearningRecommendationService>();
        services.AddAuthorizationBuilder().AddPolicy("employee-learning", p => p.RequireAuthenticatedUser().RequireAssertion(c =>
            c.Resource is HttpContext http && http.RequestServices.GetRequiredService<AuthenticatedUser>().User is { MustChangePassword: false, Role: UserRole.Employee }));
    }
    internal static void MapLearningCoach(this WebApplication app)
    {
        var managers = Configure(app.MapGroup("/api/learning-assignments").RequireAuthorization(IdentityModule.ManagerAccess));
        managers.MapPost("", async (AssignInput input, AuthenticatedUser u, LearningCoach s, CancellationToken t) =>
            TypedResults.Created("/api/learning-assignments", await s.AssignAsync(Profile.From(u.Require()), input, t)))
            .WithName("AssignLearningProgram").Produces<AssignmentView[]>(201);
        managers.MapGet("", (Guid? learningProgramId, Guid? employeeId, int? offset, int? limit, AuthenticatedUser u, LearningCoach s, CancellationToken t) =>
            s.ListAsync(Profile.From(u.Require()), learningProgramId, employeeId, offset ?? 0, limit ?? 20, t)).WithName("ListLearningAssignments");
        managers.MapGet("/{id:guid}", (Guid id, AuthenticatedUser u, LearningCoach s, CancellationToken t) => s.GetAsync(Profile.From(u.Require()), id, t)).WithName("GetLearningAssignment");
        var employees = Configure(app.MapGroup("/api/my-learning").RequireAuthorization("employee-learning"));
        employees.MapGet("", (int? offset, int? limit, AuthenticatedUser u, LearningCoach s, CancellationToken t) =>
            s.ListAsync(Profile.From(u.Require()), null, null, offset ?? 0, limit ?? 20, t)).WithName("ListMyLearning");
        employees.MapGet("/{id:guid}", Get).WithName("GetMyLearning");
        employees.MapGet("/{id:guid}/progress", Get).WithName("GetMyLearningProgress");
        employees.MapGet("/{id:guid}/recommendations", async (Guid id, AuthenticatedUser u, LearningCoach s, CancellationToken t) =>
            (await s.GetAsync(Profile.From(u.Require()), id, t)).Recommendations).WithName("GetMyLearningRecommendations");
        employees.MapGet("/{id:guid}/diagnostic", (Guid id, AuthenticatedUser u, LearningCoach s, CancellationToken t) => s.DiagnosticAsync(Profile.From(u.Require()), id, t)).WithName("GetLearningDiagnostic");
        employees.MapPost("/{id:guid}/diagnostic/submit", (Guid id, SubmitInput input, AuthenticatedUser u, LearningCoach s, CancellationToken t) => s.SubmitAsync(Profile.From(u.Require()), id, null, input, t)).WithName("SubmitLearningDiagnostic");
        employees.MapGet("/{id:guid}/lessons/{lessonId:guid}", (Guid id, Guid lessonId, AuthenticatedUser u, LearningCoach s, CancellationToken t) => s.LessonAsync(Profile.From(u.Require()), id, lessonId, t)).WithName("GetAssignedLesson");
        employees.MapGet("/{id:guid}/lessons/{lessonId:guid}/quiz", (Guid id, Guid lessonId, AuthenticatedUser u, LearningCoach s, CancellationToken t) => s.QuizAsync(Profile.From(u.Require()), id, lessonId, t)).WithName("GetLessonQuiz");
        employees.MapPost("/{id:guid}/lessons/{lessonId:guid}/attempts", (Guid id, Guid lessonId, SubmitInput input, AuthenticatedUser u, LearningCoach s, CancellationToken t) => s.SubmitAsync(Profile.From(u.Require()), id, lessonId, input, t)).WithName("SubmitLessonAttempt");
    }
    private static Task<AssignmentView> Get(Guid id, AuthenticatedUser u, LearningCoach s, CancellationToken t) => s.GetAsync(Profile.From(u.Require()), id, t);
    private static RouteGroupBuilder Configure(RouteGroupBuilder group) => group.WithTags("Learning Coach")
        .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422)
        .AddEndpointFilter<ValidateAntiforgery>().AddEndpointFilter(async (c, next) =>
        {
            try { return await next(c); }
            catch (LearningError e) { return ApiProblems.Error(e.Status, e.Code, e.Message); }
        });
}
