using SkillRoute.Api.Http;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
namespace SkillRoute.Api.Modules.Reporting;
internal static class ReportingModule
{
    internal static void AddReporting(this IServiceCollection services)
    {
        services.AddOptions<ReportingOptions>().BindConfiguration("Reporting").Validate(o=>o.WeakSkillThreshold is >=0 and <=5,"Invalid Reporting threshold.").ValidateOnStart();
        services.AddScoped<ReportingService>();
    }
    internal static void MapReporting(this WebApplication app)
    {
        var managers=Group(app.MapGroup("/api/reports").RequireAuthorization(IdentityModule.ManagerAccess));
        managers.MapGet("/overview",([AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Overview(Profile.From(u.Require()),q,t)).WithName("GetOrganizationAnalytics");
        managers.MapGet("/sales-performance",([AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Sales(Profile.From(u.Require()),q,t)).WithName("GetSalesPerformanceReport");
        var own=Group(app.MapGroup("/api/my-reports").RequireAuthorization(IdentityModule.EmployeeAccess));
        own.MapGet("/sales-performance",([AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Sales(Profile.From(u.Require()),q,t)).WithName("GetMySalesReport");
    }
    private static RouteGroupBuilder Group(RouteGroupBuilder g)=>g.WithTags("Reporting").ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404)
        .AddEndpointFilter(async(c,next)=>{try{return await next(c);}catch(ReportError e){return ApiProblems.Error(e.Status,e.Code,e.Message);}});
}
