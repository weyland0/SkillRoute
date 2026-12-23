using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SkillRoute.Api.Modules.IdentityAndOrganizations;
using SkillRoute.Api.Modules.LearningDesigner;
namespace SkillRoute.Api.Modules.LearningAndAssessment;

internal sealed record AssignInput(Guid LearningProgramId, Guid[]? EmployeeIds);
internal sealed record SubmitInput(Guid AttemptId, SubmittedAnswer[]? Answers);
internal sealed record AssignmentPage(AssignmentView[] Items, int? NextOffset);
internal sealed record LessonProgress(Guid LessonId, string Title, string Status, decimal BestScorePercent, int AttemptsUsed);
internal sealed record AttemptView(Guid Id, Guid? LessonId, int AttemptNumber, int CorrectAnswersCount, int TotalQuestionsCount,
    decimal ScorePercent, bool IsPassed, DateTimeOffset SubmittedAtUtc, ReviewedAnswer[] Answers);
internal sealed record AssignmentView(Guid Id, Guid LearningProgramId, Guid EmployeeId, string EmployeeName, string Title, string Description,
    string[] LearningObjectives, DateTimeOffset AssignedAtUtc, DateTimeOffset? CompletedAtUtc, string Status, decimal ProgressPercent,
    decimal? DiagnosticScorePercent, LessonProgress[] Lessons, Recommendation[] Recommendations, AttemptView[] Attempts,
    int PassPercent, int MaxAttempts);
internal sealed record QuizView(string Title, PublishedQuestion[] Questions, int AttemptsRemaining, int PassPercent);

internal sealed class LearningCoach(LearningDbContext db, PublishedCourseReader courses, OrganizationUsers users,
    ILearningRecommendationService recommendations, TimeProvider time)
{
    internal async Task<AssignmentView[]> AssignAsync(Profile actor, AssignInput input, CancellationToken token)
    {
        var ids = input.EmployeeIds;
        if (input.LearningProgramId == Guid.Empty || ids is null || ids.Length is < 1 or > 100 || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Length)
            throw new LearningError(400, "invalid_request", "Select 1–100 distinct employees.");
        await Course(actor.OrganizationId, input.LearningProgramId, token);
        var employees = await users.GetUsersAsync(actor.OrganizationId, ids, token);
        if (employees.Length != ids.Length || employees.Any(u => u.Role != UserRole.Employee || !u.IsActive)) throw Missing();
        if (await db.Assignments.AnyAsync(a => a.OrganizationId == actor.OrganizationId && a.LearningProgramId == input.LearningProgramId && ids.Contains(a.EmployeeId), token))
            throw Conflict("assignment_exists");
        var assignments = ids.Select(id => new LearningAssignment { Id = Guid.NewGuid(), OrganizationId = actor.OrganizationId,
            LearningProgramId = input.LearningProgramId, EmployeeId = id, AssignedByUserId = actor.Id, AssignedAtUtc = time.GetUtcNow() }).ToArray();
        db.Assignments.AddRange(assignments);
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { throw Conflict("assignment_exists"); }
        var result = new List<AssignmentView>();
        foreach (var a in assignments) result.Add(await View(a, token));
        return result.ToArray();
    }
    internal async Task<AssignmentPage> ListAsync(Profile actor, Guid? programId, Guid? employeeId, int offset, int limit, CancellationToken token)
    {
        if (offset < 0 || limit is < 1 or > 100) throw new LearningError(400, "invalid_request", "Invalid pagination.");
        var query = Accessible(actor);
        if (programId is { } p) query = query.Where(a => a.LearningProgramId == p);
        if (employeeId is { } e) query = query.Where(a => a.EmployeeId == e);
        var rows = await query.AsNoTracking().Include(a => a.Attempts).AsSingleQuery().OrderByDescending(a => a.AssignedAtUtc).ThenBy(a => a.Id).Skip(offset).Take(limit + 1).ToArrayAsync(token);
        var result = new List<AssignmentView>();
        foreach (var a in rows.Take(limit)) result.Add(await View(a, token));
        return new(result.ToArray(), rows.Length > limit ? offset + limit : null);
    }
    internal async Task<AssignmentView> GetAsync(Profile actor, Guid id, CancellationToken token) => await View(await Find(actor, id, token), token);
    internal async Task<QuizView> DiagnosticAsync(Profile actor, Guid id, CancellationToken token)
    {
        var a = await Find(actor, id, token);
        if (a.Attempts.Any(x => x.LessonId is null)) throw Conflict("diagnostic_completed");
        var c = await Course(a.OrganizationId, a.LearningProgramId, token);
        return new("Входная диагностика: " + c.Title, LearningRules.Diagnostic(c), 1, LearningRules.PassPercent);
    }
    internal async Task<PublishedLesson> LessonAsync(Profile actor, Guid id, Guid lessonId, CancellationToken token)
    {
        var a = await Find(actor, id, token); RequireDiagnostic(a);
        return GetLesson(await Course(a.OrganizationId, a.LearningProgramId, token), lessonId);
    }
    internal async Task<QuizView> QuizAsync(Profile actor, Guid id, Guid lessonId, CancellationToken token)
    {
        var a = await Find(actor, id, token); RequireDiagnostic(a);
        var lesson = GetLesson(await Course(a.OrganizationId, a.LearningProgramId, token), lessonId);
        var attempts = a.Attempts.Where(x => x.LessonId == lessonId).ToArray();
        if (!LearningRules.CanAttempt(attempts.Length, attempts.Any(Passed))) throw Conflict("attempts_unavailable");
        return new(lesson.Title, lesson.Questions, LearningRules.MaxAttempts - attempts.Length, LearningRules.PassPercent);
    }
    internal async Task<AssignmentView> SubmitAsync(Profile actor, Guid id, Guid? lessonId, SubmitInput input, CancellationToken token)
    {
        if (input.AttemptId == Guid.Empty) throw new LearningError(400, "invalid_request", "AttemptId must be a non-empty UUID.");
        await using var tx = await db.Database.BeginTransactionAsync(token);
        // Serialize every transition for this assignment, including completion and attempt numbering.
        var locked = await db.Assignments.FromSql($"SELECT * FROM learning.assignments WHERE \"OrganizationId\" = {actor.OrganizationId} AND \"Id\" = {id} AND \"EmployeeId\" = {actor.Id} FOR UPDATE").ToArrayAsync(token);
        var a = locked.SingleOrDefault() ?? throw Missing();
        await db.Entry(a).Collection(x => x.Attempts).LoadAsync(token);
        var c = await Course(a.OrganizationId, a.LearningProgramId, token);
        var questions = lessonId is { } lid ? GetLesson(c, lid).Questions : LearningRules.Diagnostic(c);
        var key = await AnswerKey(a.OrganizationId, c, token);
        var answers = LearningRules.Grade(c, questions, key, input.Answers);
        var existing = a.Attempts.SingleOrDefault(x => x.Id == input.AttemptId);
        if (existing is not null)
        {
            if (existing.LessonId != lessonId || !ReadAnswers(existing).OrderBy(x => x.QuestionId).SequenceEqual(answers.OrderBy(x => x.QuestionId))) throw Conflict("idempotency_mismatch");
            await tx.CommitAsync(token);
            return await View(a, token);
        }
        var previous = a.Attempts.Where(x => x.LessonId == lessonId).ToArray();
        if (lessonId is null && previous.Length > 0) throw Conflict("diagnostic_completed");
        if (lessonId is not null)
        {
            RequireDiagnostic(a);
            if (!LearningRules.CanAttempt(previous.Length, previous.Any(Passed))) throw Conflict("attempts_unavailable");
        }
        var attempt = new LearningAttempt { Id = input.AttemptId, OrganizationId = a.OrganizationId, AssignmentId = a.Id,
            LessonId = lessonId, AttemptNumber = previous.Length + 1, CorrectCount = answers.Count(x => x.IsCorrect), TotalCount = answers.Length,
            SubmittedAtUtc = time.GetUtcNow(), AnswersJson = JsonSerializer.Serialize(answers) };
        a.Attempts.Add(attempt);
        db.Attempts.Add(attempt);
        var passed = a.Attempts.Where(x => x.LessonId is not null && Passed(x)).Select(x => x.LessonId).Distinct().Count();
        if (LearningRules.Completed(a.Attempts.Any(x => x.LessonId is null), passed, c.Lessons.Length)) a.CompletedAtUtc ??= time.GetUtcNow();
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { throw Conflict("idempotency_mismatch"); }
        await tx.CommitAsync(token);
        return await View(a, token);
    }
    private IQueryable<LearningAssignment> Accessible(Profile actor) => db.Assignments.Where(a => a.OrganizationId == actor.OrganizationId && (actor.Role == UserRole.Manager || a.EmployeeId == actor.Id));
    private async Task<LearningAssignment> Find(Profile actor, Guid id, CancellationToken token) =>
        await Accessible(actor).AsNoTracking().Include(a => a.Attempts).AsSingleQuery().SingleOrDefaultAsync(a => a.Id == id, token) ?? throw Missing();
    private async Task<PublishedCourse> Course(Guid org, Guid id, CancellationToken token)
    {
        var c = await courses.ReadCourseAsync(org, id, token) ?? throw Missing();
        if (c.Lessons.Length == 0 || c.Lessons.Any(l => l.Questions.Length == 0)) throw Conflict("course_unavailable");
        return c;
    }
    private async Task<PublishedAnswer[]> AnswerKey(Guid organizationId, PublishedCourse course, CancellationToken token)
    {
        var key = await courses.ReadAnswerKeyAsync(organizationId, course.Id, token);
        var questions = course.Lessons.SelectMany(l => l.Questions).ToArray();
        if (key.Length != questions.Length || questions.Any(q => key.Count(k => k.QuestionId == q.Id && k.CorrectOptionIndex >= 0 && k.CorrectOptionIndex < q.Options.Length) != 1))
            throw Conflict("course_unavailable");
        return key;
    }
    private async Task<AssignmentView> View(LearningAssignment a, CancellationToken token)
    {
        var c = await Course(a.OrganizationId, a.LearningProgramId, token);
        var employee = (await users.GetUsersAsync(a.OrganizationId, [a.EmployeeId], token)).SingleOrDefault();
        var diagnostic = a.Attempts.SingleOrDefault(x => x.LessonId is null);
        var lessons = c.Lessons.Select(l => {
            var attempts = a.Attempts.Where(x => x.LessonId == l.Id).ToArray();
            return new LessonProgress(l.Id, l.Title, attempts.Any(Passed) ? "passed" : attempts.Length == 0 ? "notStarted" : "inProgress",
                LearningRules.BestScore(attempts.Select(x => (x.CorrectCount, x.TotalCount))), attempts.Length);
        }).ToArray();
        var key = await AnswerKey(a.OrganizationId, c, token);
        var history = a.Attempts.Where(x => x.LessonId is not null).OrderBy(x => x.SubmittedAtUtc).Select(x => new AttemptView(x.Id, x.LessonId,
            x.AttemptNumber, x.CorrectCount, x.TotalCount, LearningRules.Percent(x.CorrectCount, x.TotalCount), Passed(x), x.SubmittedAtUtc,
            ReadAnswers(x).Select(answer => { var k = key.Single(k => k.QuestionId == answer.QuestionId); return new ReviewedAnswer(answer.QuestionId,
                answer.SelectedOptionIndex, answer.IsCorrect, k.CorrectOptionIndex, k.Explanation); }).ToArray())).ToArray();
        return new(a.Id, a.LearningProgramId, a.EmployeeId, employee?.DisplayName ?? "Сотрудник", c.Title, c.Description, c.LearningObjectives,
            a.AssignedAtUtc, a.CompletedAtUtc, a.CompletedAtUtc is not null ? "completed" : diagnostic is not null ? "inProgress" : "notStarted",
            LearningRules.Percent(lessons.Count(l => l.Status == "passed"), lessons.Length), diagnostic is null ? null : LearningRules.Percent(diagnostic.CorrectCount, diagnostic.TotalCount),
            lessons, diagnostic is null ? [] : recommendations.Recommend(c, ReadAnswers(diagnostic)), history, LearningRules.PassPercent, LearningRules.MaxAttempts);
    }
    private static AnswerResult[] ReadAnswers(LearningAttempt a) => JsonSerializer.Deserialize<AnswerResult[]>(a.AnswersJson)!;
    private static bool Passed(LearningAttempt a) => LearningRules.Passed(a.CorrectCount, a.TotalCount);
    private static PublishedLesson GetLesson(PublishedCourse c, Guid id) => c.Lessons.SingleOrDefault(l => l.Id == id) ?? throw Missing();
    private static void RequireDiagnostic(LearningAssignment a) { if (!a.Attempts.Any(x => x.LessonId is null)) throw new LearningError(422, "diagnostic_required", "Complete the diagnostic first."); }
    private static LearningError Missing() => new(404, "not_found", "Resource not found.");
    private static LearningError Conflict(string code) => new(409, code, "Learning state conflicts with the request.");
}
