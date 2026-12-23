using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SkillRoute.Api.Modules.LearningDesigner;
namespace SkillRoute.Api.Modules.LearningAndAssessment;
internal sealed record LearningReportFilter(Guid? ProgramId=null,Guid? EmployeeId=null,string? Status=null,Guid? AssignmentId=null);
internal sealed record LearningReportRow(Guid Id,Guid ProgramId,Guid EmployeeId,DateTimeOffset AssignedAtUtc,DateTimeOffset? CompletedAtUtc,string Status,int LessonCount,int PassedLessonsCount,decimal ProgressPercent,decimal? DiagnosticScorePercent,DateTimeOffset? DiagnosticCompletedAtUtc,decimal? AverageBestTestScore);
internal sealed record LearningReportPage(LearningReportRow[] Items,int? NextOffset);
internal sealed record ReportTestAttempt(Guid LessonId,int Number,decimal ScorePercent,bool Passed,DateTimeOffset SubmittedAtUtc);
internal sealed record ReportLessonProgress(Guid Id,string Title,string Status,decimal? BestScorePercent,int AttemptsUsed,DateTimeOffset? PassedAtUtc);
internal sealed record DiagnosticTopic(Guid LessonId,string Title,int ScorePercent,bool Priority);
internal sealed record LearningReportDetail(LearningReportRow Assignment,ReportLessonProgress[] Lessons,DiagnosticTopic[] DiagnosticTopics,ReportTestAttempt[] Attempts);
internal sealed record LessonReportAggregate(Guid ProgramId,Guid EmployeeId,Guid LessonId,int AttemptedCount,int PassedCount,decimal AverageBestScore,int ExhaustedCount);
internal sealed record LearningReportAggregate(Guid ProgramId,Guid EmployeeId,int AssignmentCount,int NotStartedCount,int InProgressCount,int CompletedCount,decimal ProgressSum,int DiagnosticCount,decimal DiagnosticScoreSum,LessonReportAggregate[] Lessons);
internal sealed class LearningReportReader(LearningDbContext db,PublishedReportReader programs)
{
    private IQueryable<LearningAssignment> Query(Guid org,LearningReportFilter f)
    {
        var q=db.Assignments.AsNoTracking().Where(a=>a.OrganizationId==org);
        if(f.ProgramId is {} p)q=q.Where(a=>a.LearningProgramId==p);
        if(f.EmployeeId is {} e)q=q.Where(a=>a.EmployeeId==e);
        if(f.AssignmentId is {} id)q=q.Where(a=>a.Id==id);
        if(f.Status=="completed")q=q.Where(a=>a.CompletedAtUtc!=null);
        if(f.Status=="inProgress")q=q.Where(a=>a.CompletedAtUtc==null && a.Attempts.Any(t=>t.LessonId==null));
        if(f.Status=="notStarted")q=q.Where(a=>a.CompletedAtUtc==null && !a.Attempts.Any(t=>t.LessonId==null));
        return q;
    }
    private sealed record Attempt(Guid AssignmentId,Guid? LessonId,int Number,int Correct,int Total,DateTimeOffset Date);
    internal async Task<LearningReportPage> PageAsync(Guid org,LearningReportFilter f,int offset,int limit,CancellationToken t)
    {
        var rows=await Query(org,f).OrderByDescending(a=>a.AssignedAtUtc).ThenBy(a=>a.Id).Skip(offset).Take(limit+1)
            .Select(a=>new {a.Id,a.LearningProgramId,a.EmployeeId,a.AssignedAtUtc,a.CompletedAtUtc}).ToArrayAsync(t);
        var selected=rows.Take(limit).ToArray();var ids=selected.Select(a=>a.Id).ToArray();
        var counts=await programs.CountsAsync(org,selected.Select(a=>a.LearningProgramId).Distinct().ToArray(),t);
        var attempts=await db.Attempts.AsNoTracking().Where(a=>a.OrganizationId==org && ids.Contains(a.AssignmentId))
            .Select(a=>new Attempt(a.AssignmentId,a.LessonId,a.AttemptNumber,a.CorrectCount,a.TotalCount,a.SubmittedAtUtc)).ToArrayAsync(t);
        var items=selected.Select(a=>{
            var history=attempts.Where(x=>x.AssignmentId==a.Id).ToArray();var diagnostic=history.SingleOrDefault(x=>x.LessonId==null);
            var lessons=history.Where(x=>x.LessonId!=null).GroupBy(x=>x.LessonId).ToArray();
            var passed=lessons.Count(g=>g.Any(x=>LearningRules.Passed(x.Correct,x.Total)));
            var total=counts.Single(p=>p.Id==a.LearningProgramId).LessonCount;
            return new LearningReportRow(a.Id,a.LearningProgramId,a.EmployeeId,a.AssignedAtUtc,a.CompletedAtUtc,LearningRules.AssignmentStatus(diagnostic!=null,a.CompletedAtUtc),total,passed,
                LearningRules.Percent(passed,total),diagnostic==null?null:LearningRules.Percent(diagnostic.Correct,diagnostic.Total),diagnostic?.Date,
                lessons.Length==0?null:decimal.Round(lessons.Average(g=>LearningRules.BestScore(g.Select(x=>(x.Correct,x.Total)))),2));
        }).ToArray();return new(items,rows.Length>limit?offset+limit:null);
    }
    internal async Task<LearningReportDetail?> DetailAsync(Guid org,LearningReportFilter f,CancellationToken t)
    {
        var row=(await PageAsync(org,f,0,1,t)).Items.SingleOrDefault();if(row==null)return null;
        var course=(await programs.ReadAsync(org,[row.ProgramId],t)).Single();
        var attempts=await db.Attempts.AsNoTracking().Where(a=>a.OrganizationId==org && a.AssignmentId==row.Id)
            .Select(a=>new {a.LessonId,a.AttemptNumber,a.CorrectCount,a.TotalCount,a.SubmittedAtUtc,AnswersJson=a.LessonId==null?a.AnswersJson:null}).ToArrayAsync(t);
        var diagnostic=attempts.SingleOrDefault(a=>a.LessonId==null);
        var answers=diagnostic==null?[]:JsonSerializer.Deserialize<AnswerResult[]>(diagnostic.AnswersJson!)!;
        var lessons=course.Lessons.Select(l=>{
            var tests=attempts.Where(a=>a.LessonId==l.Id).ToArray();var passed=tests.Where(a=>LearningRules.Passed(a.CorrectCount,a.TotalCount)).OrderBy(a=>a.SubmittedAtUtc).FirstOrDefault();
            return new ReportLessonProgress(l.Id,l.Title,passed!=null?"passed":tests.Length==0?"notStarted":"inProgress",tests.Length==0?null:LearningRules.BestScore(tests.Select(x=>(x.CorrectCount,x.TotalCount))),tests.Length,passed?.SubmittedAtUtc);
        }).ToArray();
        return new(row,lessons,diagnostic==null?[]:course.Lessons.Select(l=>new DiagnosticTopic(l.Id,l.Title,answers.Any(a=>a.LessonId==l.Id && a.IsCorrect)?100:0,!answers.Any(a=>a.LessonId==l.Id && a.IsCorrect))).OrderByDescending(x=>x.Priority).ToArray(),
            attempts.Where(a=>a.LessonId!=null).OrderBy(a=>a.SubmittedAtUtc).ThenBy(a=>a.LessonId).ThenBy(a=>a.AttemptNumber).Select(a=>new ReportTestAttempt(a.LessonId!.Value,a.AttemptNumber,LearningRules.Percent(a.CorrectCount,a.TotalCount),LearningRules.Passed(a.CorrectCount,a.TotalCount),a.SubmittedAtUtc)).ToArray());
    }
    internal async Task<LearningReportAggregate[]> AggregateAsync(Guid org,LearningReportFilter f,Guid[]? programIds,Guid[]? employeeIds,bool perEmployee,CancellationToken t)
    {
        var allEmployees=Guid.Empty;
        var q=Query(org,f);if(programIds!=null)q=q.Where(a=>programIds.Contains(a.LearningProgramId));if(employeeIds!=null)q=q.Where(a=>employeeIds.Contains(a.EmployeeId));
        var groups=await q.Select(a=>new{ProgramId=a.LearningProgramId,EmployeeId=perEmployee?a.EmployeeId:allEmployees,Completed=a.CompletedAtUtc!=null,
            Diagnostic=a.Attempts.Any(x=>x.LessonId==null),Passed=a.Attempts.Where(x=>x.LessonId!=null && x.CorrectCount*100>=x.TotalCount*LearningRules.PassPercent).Select(x=>x.LessonId).Distinct().Count()})
            .GroupBy(a=>new{a.ProgramId,a.EmployeeId,a.Completed,a.Diagnostic,a.Passed}).Select(g=>new{g.Key,Count=g.Count()}).ToArrayAsync(t);
        var ids=groups.Select(g=>g.Key.ProgramId).Distinct().ToArray();var counts=await programs.CountsAsync(org,ids,t);
        var diagnostics=await db.Attempts.AsNoTracking().Join(q,a=>a.AssignmentId,a=>a.Id,(a,b)=>new{Attempt=a,Assignment=b}).Where(x=>x.Attempt.LessonId==null)
            .GroupBy(x=>new{ProgramId=x.Assignment.LearningProgramId,EmployeeId=perEmployee?x.Assignment.EmployeeId:allEmployees,x.Attempt.CorrectCount,x.Attempt.TotalCount})
            .Select(g=>new{g.Key,Count=g.Count()}).ToArrayAsync(t);
        var best=db.Attempts.AsNoTracking().Join(q,a=>a.AssignmentId,a=>a.Id,(a,b)=>new{Attempt=a,Assignment=b}).Where(x=>x.Attempt.LessonId!=null)
            .GroupBy(x=>new{ProgramId=x.Assignment.LearningProgramId,EmployeeId=perEmployee?x.Assignment.EmployeeId:allEmployees,x.Attempt.AssignmentId,x.Attempt.LessonId})
            .Select(g=>new{g.Key.ProgramId,g.Key.EmployeeId,LessonId=g.Key.LessonId!.Value,Best=Math.Round(g.Max(x=>100m*x.Attempt.CorrectCount/x.Attempt.TotalCount),2),
                Passed=g.Any(x=>x.Attempt.CorrectCount*100>=x.Attempt.TotalCount*LearningRules.PassPercent),Attempts=g.Count()});
        var lessonStats=await best.GroupBy(x=>new{x.ProgramId,x.EmployeeId,x.LessonId}).Select(g=>new LessonReportAggregate(g.Key.ProgramId,g.Key.EmployeeId,g.Key.LessonId,
            g.Count(),g.Count(x=>x.Passed),g.Average(x=>x.Best),g.Count(x=>!x.Passed && x.Attempts>=LearningRules.MaxAttempts))).ToArrayAsync(t);
        return groups.GroupBy(g=>new{g.Key.ProgramId,g.Key.EmployeeId}).Select(g=>{
            var diag=diagnostics.Where(d=>d.Key.ProgramId==g.Key.ProgramId && d.Key.EmployeeId==g.Key.EmployeeId).ToArray();var total=counts.Single(c=>c.Id==g.Key.ProgramId).LessonCount;
            return new LearningReportAggregate(g.Key.ProgramId,g.Key.EmployeeId,g.Sum(x=>x.Count),g.Where(x=>!x.Key.Diagnostic && !x.Key.Completed).Sum(x=>x.Count),
                g.Where(x=>x.Key.Diagnostic && !x.Key.Completed).Sum(x=>x.Count),g.Where(x=>x.Key.Completed).Sum(x=>x.Count),g.Sum(x=>LearningRules.Percent(x.Key.Passed,total)*x.Count),
                diag.Sum(x=>x.Count),diag.Sum(x=>LearningRules.Percent(x.Key.CorrectCount,x.Key.TotalCount)*x.Count),lessonStats.Where(x=>x.ProgramId==g.Key.ProgramId && x.EmployeeId==g.Key.EmployeeId).ToArray());
        }).ToArray();
    }
}
