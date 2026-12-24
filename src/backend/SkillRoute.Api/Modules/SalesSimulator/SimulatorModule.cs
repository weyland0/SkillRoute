using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using SkillRoute.Api.Http;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
namespace SkillRoute.Api.Modules.SalesSimulator;

internal static class SimulatorModule
{
    internal static void AddSalesSimulator(this IServiceCollection services,IConfiguration configuration)
    {
        services.AddDbContext<SimulatorDbContext>(o=>o.UseNpgsql(configuration.GetConnectionString("SkillRoute"),p=>p.MigrationsHistoryTable("__SkillRouteSimulatorMigrations")));
        services.AddOptions<SimulatorOptions>().BindConfiguration("Simulator").Validate(o=>o.MaxEmployeeMessages is >=1 and <=8 && o.MaxSessionsPerScenario is >=1 and <=10 &&
            o.MaxMessageCharacters is >=1 and <=1000 && o.MaxReplyCharacters is >=100 and <=4000 && o.MaxDocumentBytes is >=1000 and <=128000 && o.MaxContextBytes is >=8000 and <=256000 &&
            o.MaxConcurrentRequests is >=1 and <=8 && o.MaxEvaluationAttempts is >=1 and <=5 && o.EvaluationRetrySeconds is >=0 and <=3600,"Invalid Simulator configuration.").ValidateOnStart();
        services.AddKeyedSingleton(VoiceEndpoints.Slots,(provider,_)=>new SemaphoreSlim(provider.GetRequiredService<IOptions<SpeechOptions>>().Value.ConcurrentRequests));
        services.AddRateLimiter(options=>options.AddPolicy(VoiceEndpoints.Rate,context=>System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value??"anonymous",_=>new System.Threading.RateLimiting.FixedWindowRateLimiterOptions {
                PermitLimit=context.RequestServices.GetRequiredService<IOptions<SpeechOptions>>().Value.RequestsPerMinute,Window=TimeSpan.FromMinutes(1),QueueLimit=0
            })));
        services.AddScoped<SimulationAi>();services.AddScoped<SalesSimulations>();services.AddScoped<SimulationResultsReader>();services.AddScoped<SimulationReportReader>();
    }
    internal static void MapSalesSimulator(this WebApplication app)
    {
        app.MapVoice();
        var managers=Configure(app.MapGroup("/api/simulator").RequireAuthorization(IdentityModule.ManagerAccess));
        managers.MapPost("/scenarios",async(ScenarioInput x,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>{
            var result=await s.SaveScenario(Profile.From(u.Require()),null,x,t);return TypedResults.Created($"/api/simulator/scenarios/{result.Id}",result);
        }).WithName("CreateSalesScenario");
        managers.MapGet("/scenarios",(int? offset,int? limit,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.ListScenarios(Profile.From(u.Require()),offset??0,limit??20,t)).WithName("ListSalesScenarios");
        managers.MapGet("/scenarios/{id:guid}",(Guid id,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.GetScenario(Profile.From(u.Require()),id,t)).WithName("GetSalesScenario");
        managers.MapPut("/scenarios/{id:guid}",(Guid id,ScenarioInput x,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.SaveScenario(Profile.From(u.Require()),id,x,t)).WithName("UpdateSalesScenario");
        managers.MapPost("/scenarios/{id:guid}/activate",(Guid id,ScenarioVersion x,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.ChangeScenario(Profile.From(u.Require()),id,"active",x.Version,t)).WithName("ActivateSalesScenario");
        managers.MapPost("/scenarios/{id:guid}/archive",(Guid id,ScenarioVersion x,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.ChangeScenario(Profile.From(u.Require()),id,"archived",x.Version,t)).WithName("ArchiveSalesScenario");
        managers.MapGet("/results",(Guid? employeeId,Guid? scenarioId,int? offset,int? limit,AuthenticatedUser u,SimulationResultsReader s,CancellationToken t)=>s.ReadAsync(Profile.From(u.Require()),employeeId,scenarioId,offset??0,limit??20,t)).WithName("ListSimulationResults");
        var read=Configure(app.MapGroup("/api/simulator/sessions").RequireAuthorization(IdentityModule.OrganizationAccess));
        read.MapGet("/{id:guid}",(Guid id,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.Get(Profile.From(u.Require()),id,t)).WithName("GetSalesSession");
        read.MapGet("/{id:guid}/evaluation",async(Guid id,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>{
            var result=await s.Get(Profile.From(u.Require()),id,t);return TypedResults.Ok(result.Evaluation);
        }).WithName("GetSalesEvaluation");
        var employees=Configure(app.MapGroup("/api/simulator/sessions").RequireAuthorization(IdentityModule.EmployeeAccess)).RequireRateLimiting(IdentityModule.LimitAuthRequests);
        employees.MapPost("",async(StartSimulation x,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>{
            var result=await s.Start(Profile.From(u.Require()),x,t);return TypedResults.Created($"/api/simulator/sessions/{result.Id}",result);
        }).WithName("StartSalesSession");
        employees.MapPost("/{id:guid}/messages",(Guid id,SendSimulationMessage x,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.Send(Profile.From(u.Require()),id,x,t)).WithName("SendSalesMessage");
        employees.MapPost("/{id:guid}/complete",(Guid id,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.Complete(Profile.From(u.Require()),id,false,t)).WithName("CompleteSalesSession");
        employees.MapPost("/{id:guid}/evaluation/retry",(Guid id,AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.Complete(Profile.From(u.Require()),id,true,t)).WithName("RetrySalesEvaluation");
        var own=Configure(app.MapGroup("/api/simulator").RequireAuthorization(IdentityModule.EmployeeAccess));
        own.MapGet("/available-scenarios",(AuthenticatedUser u,SalesSimulations s,CancellationToken t)=>s.Available(Profile.From(u.Require()),t)).WithName("ListAvailableSalesScenarios");
        own.MapGet("/my-sessions",(Guid? scenarioId,int? offset,int? limit,AuthenticatedUser u,SimulationResultsReader s,CancellationToken t)=>s.ReadAsync(Profile.From(u.Require()),null,scenarioId,offset??0,limit??20,t)).WithName("ListMySalesSessions");
    }
    private static RouteGroupBuilder Configure(RouteGroupBuilder group)=>group.WithTags("Sales Simulator").ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422).ProducesProblem(429).ProducesProblem(502).ProducesProblem(503).ProducesProblem(504)
        .AddEndpointFilter<ValidateAntiforgery>().AddEndpointFilter(async(c,next)=>{
            try{return await next(c);}catch(SimulationError e){return ApiProblems.Error(e.Status,e.Code,e.Message);}
            catch(LlmFailure e){if(e.RetryAfter is {} r)c.HttpContext.Response.Headers.RetryAfter=r.ToString(System.Globalization.CultureInfo.InvariantCulture);return ApiProblems.Error(e.Status,e.Code,e.Message);}
        });
    private sealed record ScenarioVersion(int Version);
}
