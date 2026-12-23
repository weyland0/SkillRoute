using Microsoft.EntityFrameworkCore;
namespace SkillRoute.Api.Modules.LearningDesigner;
internal sealed record ReportLesson(Guid Id,string Title);
internal sealed record ReportProgram(Guid Id,string Title,string Description,ReportLesson[] Lessons);
internal sealed record ReportProgramPage(ReportProgram[] Items,int? NextOffset);
internal sealed record ProgramLessonCount(Guid Id,int LessonCount);
internal sealed class PublishedReportReader(LearningDesignerDbContext db)
{
    private IQueryable<LearningProgram> Published(Guid org)=>db.Programs.AsNoTracking().Where(p=>p.OrganizationId==org && p.Status==ProgramStatus.Published);
    internal Task<int> CountAsync(Guid org,Guid? program,CancellationToken t)=>Published(org).Where(p=>program==null || p.Id==program).CountAsync(t);
    private static IQueryable<ReportProgram> Project(IQueryable<LearningProgram> q)=>q.Select(p=>new ReportProgram(p.Id,p.Title,p.Description,p.Lessons.OrderBy(l=>l.SortOrder).Select(l=>new ReportLesson(l.Id,l.Title)).ToArray()));
    internal Task<ReportProgram[]> ReadAsync(Guid org,Guid[] ids,CancellationToken t)=>Project(Published(org).Where(p=>ids.Contains(p.Id))).AsSingleQuery().ToArrayAsync(t);
    internal Task<ProgramLessonCount[]> CountsAsync(Guid org,Guid[] ids,CancellationToken t)=>Published(org).Where(p=>ids.Contains(p.Id)).Select(p=>new ProgramLessonCount(p.Id,p.Lessons.Count)).ToArrayAsync(t);
    internal async Task<ReportProgramPage> PageAsync(Guid org,Guid? program,int offset,int limit,CancellationToken t)
    {
        var rows=await Project(Published(org).Where(p=>program==null || p.Id==program).OrderBy(p=>p.Title).ThenBy(p=>p.Id).Skip(offset).Take(limit+1)).AsSingleQuery().ToArrayAsync(t);
        return new(rows.Take(limit).ToArray(),rows.Length>limit?offset+limit:null);
    }
}
