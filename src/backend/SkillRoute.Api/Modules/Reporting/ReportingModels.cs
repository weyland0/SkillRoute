using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.LearningAndAssessment;
using SkillRoute.Api.Modules.LearningDesigner;
using SkillRoute.Api.Modules.SalesSimulator;
namespace SkillRoute.Api.Modules.Reporting;
internal sealed class ReportingOptions { public decimal WeakSkillThreshold {get;set;}=3m; }
internal sealed record ReportQuery(Guid? ProgramId=null,Guid? EmployeeId=null,string? Status=null,Guid? ScenarioId=null,DateTimeOffset? FromUtc=null,DateTimeOffset? ToUtc=null,string? EvaluationStatus=null,int Offset=0,int Limit=20)
{
    public Guid? ProgramId {get;set;}=ProgramId;
    public Guid? EmployeeId {get;set;}=EmployeeId;
    public string? Status {get;set;}=Status;
    public Guid? ScenarioId {get;set;}=ScenarioId;
    public DateTimeOffset? FromUtc {get;set;}=FromUtc;
    public DateTimeOffset? ToUtc {get;set;}=ToUtc;
    public string? EvaluationStatus {get;set;}=EvaluationStatus;
    public int Offset {get;set;}=Offset;
    public int Limit {get;set;}=Limit;
}
internal sealed class ReportError(int status,string code,string message):Exception(message)
{ internal int Status=>status;internal string Code=>code; }
internal sealed record ReportPage<T>(T[] Items,int? NextOffset);
internal sealed record LearningMetrics(int AssignmentCount,int NotStartedCount,int InProgressCount,int CompletedCount,int StartedCount,decimal? AverageProgress,decimal? CompletionRate,int DiagnosticCount,decimal? AverageDiagnosticScore,int TestedLessonCount,decimal? AverageBestTestScore);
internal sealed record ProgramReportRow(ReportProgram Program,LearningMetrics Metrics);
internal sealed record EmployeeReportRow(ReportEmployee Employee,LearningMetrics Metrics);
internal sealed record AssignmentReportRow(LearningReportRow Assignment,string ProgramTitle,string EmployeeName);
internal sealed record OrganizationReport(int EmployeeCount,int PublishedProgramCount,LearningMetrics Learning);
internal sealed record ProgramLessonReport(Guid LessonId,string Title,int AttemptedCount,int PassedCount,decimal? AverageBestScore,int ExhaustedCount);
internal sealed record ProgramReport(ReportProgram Program,LearningMetrics Metrics,ProgramLessonReport[] Lessons,ReportPage<AssignmentReportRow> Assignments);
internal sealed record EmployeeReport(ReportEmployee Employee,LearningMetrics Metrics,ReportPage<AssignmentReportRow> Assignments);
internal sealed record AssignmentReport(ReportEmployee Employee,ReportProgram Program,LearningReportDetail Learning,SalesReport Sales);
internal sealed record CriterionReport(string Code,string Name,decimal? AverageScore,int SampleCount,bool? NeedsPractice);
internal sealed record SalesHistoryRow:ReportSimulationRow
{
    public string ProgramTitle {get;}
    public string EmployeeName {get;}
    internal SalesHistoryRow(ReportSimulationRow s,string programTitle,string employeeName):base(s.Id,s.AssignmentId,s.ProgramId,s.EmployeeId,s.ScenarioId,s.ScenarioTitle,s.StartedAtUtc,s.CompletedAtUtc,s.Status,s.EvaluationStatus,s.MessageCount,s.ScorePercent)
    {ProgramTitle=programTitle;EmployeeName=employeeName;}
}
internal sealed record SalesReport(SimulationReportAggregate Metrics,CriterionReport[] Criteria,decimal WeakSkillThreshold,ReportPage<SalesHistoryRow> History,ReportScenarioChoice[] Scenarios);
internal static class ReportRules
{
    internal static decimal? Mean(decimal sum,int count)=>count==0?null:decimal.Round(sum/count,2);
    internal static decimal? Completion(int completed,int total)=>Mean(completed*100m,total);
    internal static LearningMetrics Learning(IEnumerable<LearningReportAggregate> source)
    {
        var rows=source.ToArray();var total=rows.Sum(x=>x.AssignmentCount);var completed=rows.Sum(x=>x.CompletedCount);var notStarted=rows.Sum(x=>x.NotStartedCount);var diagnostics=rows.Sum(x=>x.DiagnosticCount);
        var lessons=rows.SelectMany(x=>x.Lessons).ToArray();var tested=lessons.Sum(l=>l.AttemptedCount);
        return new(total,notStarted,rows.Sum(x=>x.InProgressCount),completed,total-notStarted,Mean(rows.Sum(x=>x.ProgressSum),total),Completion(completed,total),diagnostics,Mean(rows.Sum(x=>x.DiagnosticScoreSum),diagnostics),tested,Mean(lessons.Sum(l=>l.AverageBestScore*l.AttemptedCount),tested));
    }
    internal static readonly Dictionary<string,string> CriteriaNames=new(){["NeedsDiscovery"]="Выявление потребностей",["ProductPresentation"]="Презентация продукта",["ObjectionHandling"]="Работа с возражениями",["ArgumentAccuracy"]="Корректность аргументации",["Closing"]="Завершение переговоров"};
    internal static CriterionReport[] Criteria(ReportCriterionAverage[] rows,decimal threshold)=>CriteriaNames.Select(x=>{
        var a=rows.SingleOrDefault(r=>r.Code==x.Key);return new CriterionReport(x.Key,x.Value,a==null?null:decimal.Round(a.AverageScore,2),a?.SampleCount??0,a==null?null:a.AverageScore<threshold);
    }).ToArray();
}
