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
        managers.MapGet("/programs",([AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Programs(Profile.From(u.Require()),q,t)).WithName("ListProgramReports");
        managers.MapGet("/programs/{id:guid}",(Guid id,[AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Program(Profile.From(u.Require()),id,q,t)).WithName("GetProgramReport");
        managers.MapGet("/employees",([AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Employees(Profile.From(u.Require()),q,t)).WithName("ListEmployeeReports");
        managers.MapGet("/employees/{id:guid}",(Guid id,[AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Employee(Profile.From(u.Require()),id,q,t)).WithName("GetEmployeeReport");
        managers.MapGet("/assignments/{id:guid}",(Guid id,[AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Assignment(Profile.From(u.Require()),id,q,t)).WithName("GetAssignmentReport");
        managers.MapGet("/sales-performance",([AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Sales(Profile.From(u.Require()),q,t)).WithName("GetSalesPerformanceReport");
        managers.MapGet("/employees/{id:guid}/sales-performance",(Guid id,[AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>{q.EmployeeId=id;return s.Sales(Profile.From(u.Require()),q,t);}).WithName("GetEmployeeSalesReport");
        var own=Group(app.MapGroup("/api/my-reports").RequireAuthorization("employee-learning"));
        own.MapGet("/overview",([AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>{var actor=Profile.From(u.Require());return s.Employee(actor,actor.Id,q,t);}).WithName("GetMyLearningReport");
        own.MapGet("/assignments/{id:guid}",(Guid id,[AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Assignment(Profile.From(u.Require()),id,q,t)).WithName("GetMyAssignmentReport");
        own.MapGet("/sales-performance",([AsParameters] ReportQuery q,AuthenticatedUser u,ReportingService s,CancellationToken t)=>s.Sales(Profile.From(u.Require()),q,t)).WithName("GetMySalesReport");
    }
    private static RouteGroupBuilder Group(RouteGroupBuilder g)=>g.WithTags("Reporting").ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404)
        .AddEndpointFilter(async(c,next)=>{try{return await next(c);}catch(ReportError e){return ApiProblems.Error(e.Status,e.Code,e.Message);}});
}
