using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
namespace SkillRoute.Api.Modules.SalesSimulator;
internal sealed record SimulationReportFilter(Guid? ProgramId=null,Guid? EmployeeId=null,Guid? AssignmentId=null,Guid? ScenarioId=null,DateTimeOffset? FromUtc=null,DateTimeOffset? ToUtc=null,string? EvaluationStatus=null);
internal sealed record ReportCriterionAverage(string Code,decimal AverageScore,int SampleCount);
internal record ReportSimulationRow(Guid Id,Guid AssignmentId,Guid ProgramId,Guid EmployeeId,Guid ScenarioId,string ScenarioTitle,DateTimeOffset StartedAtUtc,DateTimeOffset? CompletedAtUtc,string Status,string EvaluationStatus,int MessageCount,int? ScorePercent);
internal sealed record ReportScenarioChoice(Guid Id,string Title);
internal sealed record SimulationReportPage(ReportSimulationRow[] Items,int? NextOffset);
internal sealed record SavedSimulationAdvice(Guid SessionId,Guid AssignmentId,Guid ProgramId,Guid EmployeeId,Guid ScenarioId,DateTimeOffset StartedAtUtc,int ScorePercent,string Provider,EvaluationResult Result);
internal sealed record SimulationReportAggregate(int SessionCount,int CompletedCount,int EvaluatedCount,int FailedCount,decimal? AverageScore,int? BestScore,SavedSimulationAdvice? Latest,ReportCriterionAverage[] Criteria);
internal sealed class SimulationReportReader(SimulatorDbContext db)
{
    private IQueryable<SimulationSession> Query(Profile actor,SimulationReportFilter f)
    {
        var q=db.Sessions.AsNoTracking().Where(s=>s.OrganizationId==actor.OrganizationId && (actor.Role==UserRole.Manager || s.EmployeeId==actor.Id));
        if(f.ProgramId is {} p)q=q.Where(s=>s.ProgramId==p);if(f.EmployeeId is {} e)q=q.Where(s=>s.EmployeeId==e);if(f.AssignmentId is {} a)q=q.Where(s=>s.AssignmentId==a);
        if(f.ScenarioId is {} c)q=q.Where(s=>s.ScenarioId==c);if(f.FromUtc is {} from)q=q.Where(s=>s.StartedAtUtc>=from);if(f.ToUtc is {} to)q=q.Where(s=>s.StartedAtUtc<to);
        if(f.EvaluationStatus!=null)q=q.Where(s=>s.EvaluationStatus==f.EvaluationStatus);return q;
    }
    internal Task<ReportScenarioChoice[]> ScenariosAsync(Profile actor,SimulationReportFilter f,CancellationToken t)=>
        Query(actor,f).Join(db.Scenarios.AsNoTracking().Where(c=>c.OrganizationId==actor.OrganizationId),s=>s.ScenarioId,c=>c.Id,(s,c)=>new {c.Id,c.Title}).Distinct().OrderBy(c=>c.Title).ThenBy(c=>c.Id).Select(c=>new ReportScenarioChoice(c.Id,c.Title)).ToArrayAsync(t);
    internal async Task<SimulationReportPage> PageAsync(Profile actor,SimulationReportFilter f,int offset,int limit,CancellationToken t)
    {
        var rows=await Query(actor,f).OrderByDescending(s=>s.StartedAtUtc).ThenBy(s=>s.Id).Skip(offset).Take(limit+1)
            .Select(s=>new ReportSimulationRow(s.Id,s.AssignmentId,s.ProgramId,s.EmployeeId,s.ScenarioId,db.Scenarios.Where(c=>c.OrganizationId==actor.OrganizationId && c.Id==s.ScenarioId).Select(c=>c.Title).First(),
                s.StartedAtUtc,s.CompletedAtUtc,s.Status,s.EvaluationStatus,s.Messages.Count(m=>m.Role=="employee"),s.Status=="completed" && s.EvaluationStatus=="completed" && s.Evaluation!=null?s.Evaluation.ScorePercent:null)).ToArrayAsync(t);
        return new(rows.Take(limit).ToArray(),rows.Length>limit?offset+limit:null);
    }
    internal async Task<SimulationReportAggregate> AggregateAsync(Profile actor,SimulationReportFilter f,CancellationToken t)
    {
        var q=Query(actor,f);var totals=await q.GroupBy(s=>1).Select(g=>new{Count=g.Count(),Completed=g.Count(s=>s.Status=="completed"),Failed=g.Count(s=>s.EvaluationStatus=="failed")}).SingleOrDefaultAsync(t);
        var valid=q.Where(s=>s.Status=="completed" && s.EvaluationStatus=="completed" && s.Evaluation!=null);
        var scores=await valid.GroupBy(s=>1).Select(g=>new{Count=g.Count(),Average=g.Average(s=>(decimal)s.Evaluation!.ScorePercent),Best=g.Max(s=>s.Evaluation!.ScorePercent)}).SingleOrDefaultAsync(t);
        var last=await valid.OrderByDescending(s=>s.StartedAtUtc).ThenBy(s=>s.Id).Select(s=>new{s.Id,s.AssignmentId,s.ProgramId,s.EmployeeId,s.ScenarioId,s.StartedAtUtc,s.Evaluation!.ScorePercent,s.Evaluation.Provider,s.Evaluation.ResultJson}).FirstOrDefaultAsync(t);
        // JSON aggregation stays in the owning module and in PostgreSQL; no transcripts or full evaluation history are loaded.
        var criteria=await db.Database.SqlQuery<ReportCriterionAverage>($"""
            SELECT c->>'code' AS "Code", AVG((c->>'score')::numeric) AS "AverageScore", COUNT(*)::int AS "SampleCount"
            FROM simulator.sessions s JOIN simulator.evaluations e ON e."SessionId"=s."Id"
            CROSS JOIN LATERAL jsonb_array_elements(e."ResultJson"->'criteria') c
            WHERE s."OrganizationId"={actor.OrganizationId} AND ({actor.Role==UserRole.Manager} OR s."EmployeeId"={actor.Id})
              AND s."Status"='completed' AND s."EvaluationStatus"='completed'
              AND ({f.ProgramId}::uuid IS NULL OR s."ProgramId"={f.ProgramId}::uuid)
              AND ({f.EmployeeId}::uuid IS NULL OR s."EmployeeId"={f.EmployeeId}::uuid)
              AND ({f.AssignmentId}::uuid IS NULL OR s."AssignmentId"={f.AssignmentId}::uuid)
              AND ({f.ScenarioId}::uuid IS NULL OR s."ScenarioId"={f.ScenarioId}::uuid)
              AND ({f.FromUtc}::timestamptz IS NULL OR s."StartedAtUtc">={f.FromUtc}::timestamptz)
              AND ({f.ToUtc}::timestamptz IS NULL OR s."StartedAtUtc"<{f.ToUtc}::timestamptz)
              AND ({f.EvaluationStatus}::text IS NULL OR s."EvaluationStatus"={f.EvaluationStatus}::text)
            GROUP BY c->>'code' ORDER BY c->>'code'
            """).ToArrayAsync(t);
        return new(totals?.Count??0,totals?.Completed??0,scores?.Count??0,totals?.Failed??0,scores?.Average,scores?.Best,
            last==null?null:new(last.Id,last.AssignmentId,last.ProgramId,last.EmployeeId,last.ScenarioId,last.StartedAtUtc,last.ScorePercent,last.Provider,JsonSerializer.Deserialize<EvaluationResult>(last.ResultJson,SimulationRules.Json)!),criteria);
    }
}
