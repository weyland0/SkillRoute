using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.SalesSimulator;
namespace SkillRoute.Api.Modules.Reporting;
internal sealed class ReportingOptions { public decimal WeakSkillThreshold {get;set;}=3m; }
internal sealed record ReportQuery(Guid? EmployeeId=null,Guid? ScenarioId=null,DateTimeOffset? FromUtc=null,DateTimeOffset? ToUtc=null,string? EvaluationStatus=null,int Offset=0,int Limit=20);
internal sealed class ReportError(int status,string code,string message):Exception(message)
{ internal int Status=>status;internal string Code=>code; }
internal sealed record ReportPage<T>(T[] Items,int? NextOffset);
internal sealed record OrganizationReport(int EmployeeCount,int ScenarioCount,int SessionCount,int EvaluatedCount,decimal? AverageScore);
internal sealed record CriterionReport(string Code,string Name,decimal? AverageScore,int SampleCount,bool? NeedsPractice);
internal sealed record SalesHistoryRow:ReportSimulationRow
{
    public string EmployeeName {get;}
    internal SalesHistoryRow(ReportSimulationRow s,string employeeName):base(s.Id,s.EmployeeId,s.ScenarioId,s.ScenarioTitle,s.StartedAtUtc,s.CompletedAtUtc,s.Status,s.EvaluationStatus,s.MessageCount,s.ScorePercent)
    {EmployeeName=employeeName;}
}
internal sealed record SalesReport(SimulationReportAggregate Metrics,CriterionReport[] Criteria,decimal WeakSkillThreshold,ReportPage<SalesHistoryRow> History,ReportScenarioChoice[] Scenarios);
internal static class ReportRules
{
    internal static readonly Dictionary<string,string> CriteriaNames=new(){["NeedsDiscovery"]="Выявление потребностей",["ProductPresentation"]="Презентация продукта",["ObjectionHandling"]="Работа с возражениями",["ArgumentAccuracy"]="Корректность аргументации",["Closing"]="Завершение переговоров"};
    internal static CriterionReport[] Criteria(ReportCriterionAverage[] rows,decimal threshold)=>CriteriaNames.Select(x=>{
        var a=rows.SingleOrDefault(r=>r.Code==x.Key);return new CriterionReport(x.Key,x.Value,a==null?null:decimal.Round(a.AverageScore,2),a?.SampleCount??0,a==null?null:a.AverageScore<threshold);
    }).ToArray();
}
