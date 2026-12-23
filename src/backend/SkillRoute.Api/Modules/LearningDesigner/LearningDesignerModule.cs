using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SkillRoute.Api.Http;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.KnowledgeBase;

namespace SkillRoute.Api.Modules.LearningDesigner;

internal static class LearningDesignerModule
{
    internal static void AddLearningDesigner(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<LearningDesignerDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("SkillRoute"),
                postgres => postgres.MigrationsHistoryTable("__SkillRouteDesignerMigrations")));
        services.AddScoped<LearningPrograms>();
        services.AddScoped<CourseGenerator>();
        services.AddScoped<PublishedCourseReader>();
        services.AddScoped<PublishedReportReader>();
        services.AddSingleton<GenerationGate>();
    }

    internal static void MapLearningDesigner(this WebApplication app)
    {
        var programs = app.MapGroup("/api/programs").WithTags("Learning Designer")
            .RequireAuthorization(IdentityModule.ManagerAccess)
            .AddEndpointFilter<ValidateAntiforgery>()
            .AddEndpointFilter(async (context, next) =>
            {
                try { return await next(context); }
                catch (DesignerError error) { return ApiProblems.Error(error.Status, error.Code, error.Message); }
                catch (DocumentError error) { return ApiProblems.Error(error.Status, error.Code, error.Message); }
                catch (LlmFailure error)
                {
                    if (error.RetryAfter is { } retry)
                        context.HttpContext.Response.Headers.RetryAfter = retry.ToString(CultureInfo.InvariantCulture);
                    return ApiProblems.Error(error.Status, error.Code, error.Message);
                }
            });

        programs.MapGet("/generation-settings", (LearningPrograms service, AuthenticatedUser account, IOptions<AiOptions> ai) =>
            TypedResults.Ok(new GenerationSettings(ai.Value.Provider.ToLowerInvariant(),
                service.IsConfigured(account.Require().OrganizationId), CourseValidation.MaxDocuments,
                CourseValidation.MaxLessons, CourseValidation.MaxQuestions)))
            .WithName("GetGenerationSettings");
        programs.MapPost("/generate", Generate).WithName("GenerateLearningProgram")
            .Produces<ProgramView>(201).ProducesProblem(400).ProducesProblem(401).ProducesProblem(403)
            .ProducesProblem(404).ProducesProblem(409).ProducesProblem(422).ProducesProblem(429)
            .ProducesProblem(502).ProducesProblem(503).ProducesProblem(504);
        programs.MapGet("", (int? limit, string? cursor, string? status, AuthenticatedUser account,
            LearningPrograms service, CancellationToken token) =>
                service.ListAsync(account.Require().OrganizationId, limit ?? 20, cursor, status, token))
            .WithName("ListLearningPrograms").Produces<ProgramPage>().ProducesProblem(400)
            .ProducesProblem(401).ProducesProblem(403);
        programs.MapGet("/{id:guid}", Get).WithName("GetLearningProgram").Produces<ProgramView>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        programs.MapPut("/{id:guid}", Update).WithName("UpdateLearningProgram").Produces<ProgramView>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .ProducesProblem(412).ProducesProblem(422).ProducesProblem(428);
        programs.MapPost("/{id:guid}/publish", Publish).WithName("PublishLearningProgram").Produces<ProgramView>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .ProducesProblem(412).ProducesProblem(422).ProducesProblem(428);
        programs.MapDelete("/{id:guid}", Delete).WithName("DeleteLearningProgram").Produces(204)
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(409).ProducesProblem(412).ProducesProblem(428);
    }

    private static async Task<IResult> Generate(GenerationInput input, HttpContext context, AuthenticatedUser account,
        LearningPrograms service, CancellationToken token)
    {
        Guid? key = null;
        if (context.Request.Headers.TryGetValue("Idempotency-Key", out var value))
        {
            if (value.Count != 1 || !Guid.TryParse(value[0], out var parsed) || parsed == Guid.Empty)
                throw new DesignerError(400, "invalid_request", "Idempotency-Key must be a non-empty UUID.");
            key = parsed;
        }
        var user = account.Require();
        var program = await service.GenerateAsync(user.OrganizationId, user.Id, input, key, token);
        SetETag(context, program);
        return TypedResults.Created($"/api/programs/{program.Id}", program);
    }

    private static async Task<IResult> Get(Guid id, HttpContext context, AuthenticatedUser account,
        LearningPrograms service, CancellationToken token)
    {
        var program = await service.GetAsync(account.Require().OrganizationId, id, token);
        SetETag(context, program);
        return TypedResults.Ok(program);
    }

    private static async Task<IResult> Update(Guid id, DraftContent input, HttpContext context, AuthenticatedUser account,
        LearningPrograms service, CancellationToken token)
    {
        var program = await service.UpdateAsync(account.Require().OrganizationId, id, Revision(context), input, token);
        SetETag(context, program);
        return TypedResults.Ok(program);
    }

    private static async Task<IResult> Publish(Guid id, PublishRequest input, HttpContext context, AuthenticatedUser account,
        LearningPrograms service, CancellationToken token)
    {
        var user = account.Require();
        var program = await service.PublishAsync(user.OrganizationId, user.Id, id, Revision(context), input.ReviewConfirmed, token);
        SetETag(context, program);
        return TypedResults.Ok(program);
    }

    private static async Task<IResult> Delete(Guid id, HttpContext context, AuthenticatedUser account,
        LearningPrograms service, CancellationToken token)
    {
        await service.DeleteAsync(account.Require().OrganizationId, id, Revision(context), token);
        return TypedResults.NoContent();
    }

    private static void SetETag(HttpContext context, ProgramView program) =>
        context.Response.Headers.ETag = "\"" + program.Revision.ToString(CultureInfo.InvariantCulture) + "\"";

    private static int Revision(HttpContext context)
    {
        if (!context.Request.Headers.TryGetValue("If-Match", out var header))
            throw new DesignerError(428, "precondition_required", "Send the program revision in If-Match.");
        if (header.Count != 1 || header[0] is not { Length: >= 3 } value || value[0] != '"' || value[^1] != '"' ||
            !int.TryParse(value.AsSpan(1, value.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var revision) ||
            revision < 1)
        {
            throw new DesignerError(400, "invalid_request", "Invalid program revision.");
        }
        return revision;
    }

    private sealed record PublishRequest(bool ReviewConfirmed);
    private sealed record GenerationSettings(string Provider, bool Available, int MaxDocuments, int MaxLessons, int MaxQuestionsPerLesson);
}
