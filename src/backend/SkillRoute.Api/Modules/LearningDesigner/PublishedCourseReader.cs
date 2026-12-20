using Microsoft.EntityFrameworkCore;

namespace SkillRoute.Api.Modules.LearningDesigner;

internal sealed class PublishedCourseReader(LearningDesignerDbContext db)
{
    internal Task<PublishedCourse?> ReadCourseAsync(Guid organizationId, Guid programId, CancellationToken token) =>
        Published(organizationId, programId).AsSingleQuery().Select(program => new PublishedCourse(program.Id, program.Title,
            program.Description, program.LearningObjectives, program.Lessons.OrderBy(lesson => lesson.SortOrder)
                .Select(lesson => new PublishedLesson(lesson.Id, lesson.Title, lesson.Content, lesson.Questions
                    .OrderBy(question => question.SortOrder)
                    .Select(question => new PublishedQuestion(question.Id, question.Text, question.Options)).ToArray()))
                .ToArray())).SingleOrDefaultAsync(token);

    internal Task<PublishedAnswer[]> ReadAnswerKeyAsync(Guid organizationId, Guid programId, CancellationToken token) =>
        Published(organizationId, programId).SelectMany(program => program.Lessons)
            .SelectMany(lesson => lesson.Questions, (lesson, question) => new { LessonOrder = lesson.SortOrder, Question = question })
            .OrderBy(row => row.LessonOrder).ThenBy(row => row.Question.SortOrder)
            .Select(row => new PublishedAnswer(row.Question.Id, row.Question.CorrectOptionIndex, row.Question.Explanation))
            .ToArrayAsync(token);

    private IQueryable<LearningProgram> Published(Guid organizationId, Guid programId) =>
        db.Programs.AsNoTracking().Where(program => program.OrganizationId == organizationId &&
            program.Id == programId && program.Status == ProgramStatus.Published);
}
