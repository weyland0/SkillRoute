using Microsoft.Extensions.Options;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.LearningAndAssessment;
using SkillRoute.Api.Modules.LearningDesigner;
using SkillRoute.Api.Modules.SalesSimulator;
namespace SkillRoute.Api.Modules.Reporting;
internal sealed class ReportingService(EmployeeReportReader employees,PublishedReportReader programs,LearningReportReader learning,SimulationReportReader sales,OrganizationUsers employeeNames,IOptions<ReportingOptions> options)
{
    internal static void Validate(ReportQuery q)
    {
        if(q.Offset<0 || q.Limit is <1 or >100 || q.Status is not(null or "notStarted" or "inProgress" or "completed") || q.EvaluationStatus is not(null or "notStarted" or "completed" or "failed") || q.FromUtc>=q.ToUtc ||
            q.ProgramId==Guid.Empty || q.EmployeeId==Guid.Empty || q.ScenarioId==Guid.Empty)throw new ReportError(400,"invalid_request","Invalid report filters or pagination.");
        q.FromUtc=q.FromUtc?.ToUniversalTime();q.ToUtc=q.ToUtc?.ToUniversalTime();
    }
    private static LearningReportFilter Filter(Profile actor,ReportQuery q,Guid? id=null)=>new(q.ProgramId,actor.Role==UserRole.Employee?actor.Id:q.EmployeeId,q.Status,id);
    private static SimulationReportFilter SalesFilter(Profile actor,ReportQuery q,Guid? assignment=null)=>new(q.ProgramId,actor.Role==UserRole.Employee?actor.Id:q.EmployeeId,assignment,q.ScenarioId,q.FromUtc,q.ToUtc,q.EvaluationStatus);
    private async Task Scope(Profile actor,ReportQuery q,CancellationToken t)
    {
        Validate(q);if(actor.Role==UserRole.Employee && q.EmployeeId is {} e && e!=actor.Id)throw Missing();
        if(q.EmployeeId is {} id) _=await employees.GetAsync(actor.OrganizationId,id,t)??throw Missing();
        if(q.ProgramId is {} p && (await programs.ReadAsync(actor.OrganizationId,[p],t)).Length==0)throw Missing();
    }
    internal async Task<OrganizationReport> Overview(Profile actor,ReportQuery q,CancellationToken t)
    {
        await Scope(actor,q,t);var aggregates=await learning.AggregateAsync(actor.OrganizationId,Filter(actor,q),null,null,false,t);
        return new(await employees.CountAsync(actor.OrganizationId,q.EmployeeId,t),await programs.CountAsync(actor.OrganizationId,q.ProgramId,t),ReportRules.Learning(aggregates));
    }
    internal async Task<ReportPage<ProgramReportRow>> Programs(Profile actor,ReportQuery q,CancellationToken t)
    {
        await Scope(actor,q,t);var page=await programs.PageAsync(actor.OrganizationId,q.ProgramId,q.Offset,q.Limit,t);
        var aggregates=await learning.AggregateAsync(actor.OrganizationId,Filter(actor,q),page.Items.Select(p=>p.Id).ToArray(),null,false,t);
        return new(page.Items.Select(p=>new ProgramReportRow(p,ReportRules.Learning(aggregates.Where(a=>a.ProgramId==p.Id)))).ToArray(),page.NextOffset);
    }
    internal async Task<ProgramReport> Program(Profile actor,Guid id,ReportQuery q,CancellationToken t)
    {
        q.ProgramId=id;await Scope(actor,q,t);var program=(await programs.ReadAsync(actor.OrganizationId,[id],t)).Single();
        var aggregates=await learning.AggregateAsync(actor.OrganizationId,Filter(actor,q),[id],null,false,t);
        var lessons=program.Lessons.Select(l=>{var a=aggregates.SelectMany(x=>x.Lessons).SingleOrDefault(x=>x.LessonId==l.Id);return new ProgramLessonReport(l.Id,l.Title,a?.AttemptedCount??0,a?.PassedCount??0,a==null?null:decimal.Round(a.AverageBestScore,2),a?.ExhaustedCount??0);}).ToArray();
        return new(program,ReportRules.Learning(aggregates),lessons,await AssignmentPage(actor,q,t));
    }
    internal async Task<ReportPage<EmployeeReportRow>> Employees(Profile actor,ReportQuery q,CancellationToken t)
    {
        await Scope(actor,q,t);var page=await employees.PageAsync(actor.OrganizationId,q.EmployeeId,q.Offset,q.Limit,t);
        var aggregates=await learning.AggregateAsync(actor.OrganizationId,Filter(actor,q),null,page.Items.Select(e=>e.Id).ToArray(),true,t);
        return new(page.Items.Select(e=>new EmployeeReportRow(e,ReportRules.Learning(aggregates.Where(a=>a.EmployeeId==e.Id)))).ToArray(),page.NextOffset);
    }
    internal async Task<EmployeeReport> Employee(Profile actor,Guid id,ReportQuery q,CancellationToken t)
    {
        if(actor.Role==UserRole.Employee && q.EmployeeId is {} other && other!=actor.Id)throw Missing();
        q.EmployeeId=id;await Scope(actor,q,t);var employee=await employees.GetAsync(actor.OrganizationId,id,t)??throw Missing();
        var aggregates=await learning.AggregateAsync(actor.OrganizationId,Filter(actor,q),null,[id],true,t);
        return new(employee,ReportRules.Learning(aggregates),await AssignmentPage(actor,q,t));
    }
    private async Task<ReportPage<AssignmentReportRow>> AssignmentPage(Profile actor,ReportQuery q,CancellationToken t)
    {
        var page=await learning.PageAsync(actor.OrganizationId,Filter(actor,q),q.Offset,q.Limit,t);
        var catalog=await programs.ReadAsync(actor.OrganizationId,page.Items.Select(a=>a.ProgramId).Distinct().ToArray(),t);
        // One batch identity read for the page, without per-assignment calls.
        var ids=page.Items.Select(a=>a.EmployeeId).Distinct().ToArray();
        // Names come from the already tenant-scoped employee catalog in a bounded page, not from EF entities.
        var names=new Dictionary<Guid,string>();
        if(ids.Length>0)
        {
            var users=await employeeNames.GetUsersAsync(actor.OrganizationId,ids,t);
            foreach(var u in users)names[u.Id]=u.DisplayName;
        }
        return new(page.Items.Select(a=>new AssignmentReportRow(a,catalog.Single(p=>p.Id==a.ProgramId).Title,names.GetValueOrDefault(a.EmployeeId,"Сотрудник"))).ToArray(),page.NextOffset);
    }
    internal async Task<AssignmentReport> Assignment(Profile actor,Guid id,ReportQuery q,CancellationToken t)
    {
        await Scope(actor,q,t);var detail=await learning.DetailAsync(actor.OrganizationId,Filter(actor,q,id),t)??throw Missing();
        var employee=await employees.GetAsync(actor.OrganizationId,detail.Assignment.EmployeeId,t)??throw Missing();
        var program=(await programs.ReadAsync(actor.OrganizationId,[detail.Assignment.ProgramId],t)).Single();
        return new(employee,program,detail,await Sales(actor,q,t,id));
    }
    internal async Task<SalesReport> Sales(Profile actor,ReportQuery q,CancellationToken t,Guid? assignment=null)
    {
        await Scope(actor,q,t);var f=SalesFilter(actor,q,assignment);var metrics=await sales.AggregateAsync(actor,f,t);
        var page=await sales.PageAsync(actor,f,q.Offset,q.Limit,t);
        var catalog=await programs.ReadAsync(actor.OrganizationId,page.Items.Select(x=>x.ProgramId).Distinct().ToArray(),t);
        var names=await employeeNames.GetUsersAsync(actor.OrganizationId,page.Items.Select(x=>x.EmployeeId).Distinct().ToArray(),t);
        var history=new ReportPage<SalesHistoryRow>(page.Items.Select(x=>new SalesHistoryRow(x,catalog.Single(p=>p.Id==x.ProgramId).Title,names.Single(n=>n.Id==x.EmployeeId).DisplayName)).ToArray(),page.NextOffset);
        return new(metrics,ReportRules.Criteria(metrics.Criteria,options.Value.WeakSkillThreshold),options.Value.WeakSkillThreshold,history,await sales.ScenariosAsync(actor,f with {ScenarioId=null,FromUtc=null,ToUtc=null,EvaluationStatus=null},t));
    }
    private static ReportError Missing()=>new(404,"not_found","Report resource not found.");
}
