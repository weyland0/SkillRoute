using Microsoft.EntityFrameworkCore;
namespace SkillRoute.Api.Modules.LearningAndAssessment;

internal sealed record SimulationAssignment(Guid Id, Guid ProgramId, Guid EmployeeId, bool DiagnosticCompleted);
internal sealed class LearningAssignmentReader(LearningDbContext db)
{
    internal Task<SimulationAssignment?> ReadAsync(Guid organizationId, Guid assignmentId, Guid employeeId, CancellationToken token) =>
        db.Assignments.AsNoTracking().Where(a => a.OrganizationId == organizationId && a.Id == assignmentId && a.EmployeeId == employeeId)
            .Select(a => new SimulationAssignment(a.Id, a.LearningProgramId, a.EmployeeId, a.Attempts.Any(t => t.LessonId == null))).SingleOrDefaultAsync(token);
}
