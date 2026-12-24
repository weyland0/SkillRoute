using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.SalesSimulator;
using Microsoft.Extensions.Options;
namespace SkillRoute.Api.Modules.Reporting;
internal sealed class ReportingService(SimulationReportReader simulations,EmployeeReportReader users,IOptions<ReportingOptions> options)
{
    private static SimulationReportFilter Filter(ReportQuery q)
    {
        if(q.Offset<0 || q.Limit is <1 or >100 || (q.FromUtc!=null && q.ToUtc!=null && q.FromUtc>=q.ToUtc) ||
            (q.EvaluationStatus!=null && q.EvaluationStatus is not ("notStarted" or "completed" or "failed")))
            throw new ReportError(400,"invalid_request","Invalid report filters.");
        return new(q.EmployeeId,q.ScenarioId,q.FromUtc?.ToUniversalTime(),q.ToUtc?.ToUniversalTime(),q.EvaluationStatus);
    }
    internal async Task<OrganizationReport> Overview(Profile actor,ReportQuery q,CancellationToken t)
    {
        var f=Filter(q);var totals=await simulations.AggregateAsync(actor,f,t);
        return new(await users.CountAsync(actor.OrganizationId,null,t),await simulations.CountScenariosAsync(actor.OrganizationId,t),totals.SessionCount,totals.EvaluatedCount,totals.AverageScore);
    }
    internal async Task<SalesReport> Sales(Profile actor,ReportQuery q,CancellationToken t)
    {
        var f=Filter(q);var totals=await simulations.AggregateAsync(actor,f,t);var page=await simulations.PageAsync(actor,f,q.Offset,q.Limit,t);
        var staff=await users.PageAsync(actor.OrganizationId,null,0,100,t);
        var rows=new List<SalesHistoryRow>();
        foreach(var row in page.Items) {
            var person=staff.Items.SingleOrDefault(x=>x.Id==row.EmployeeId) ?? await users.GetAsync(actor.OrganizationId,row.EmployeeId,t);
            rows.Add(new(row,person==null?"Сотрудник":person.FirstName+" "+person.LastName));
        }
        return new(totals,ReportRules.Criteria(totals.Criteria,options.Value.WeakSkillThreshold),options.Value.WeakSkillThreshold,new(rows.ToArray(),page.NextOffset),await simulations.ScenariosAsync(actor,f,t));
    }
}
