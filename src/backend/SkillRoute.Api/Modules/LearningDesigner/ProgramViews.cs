namespace SkillRoute.Api.Modules.LearningDesigner;

internal sealed record SourceView(Guid DocumentId, string FileName);
internal sealed record ProgramSummary(Guid Id, string Title, string Description, int LessonCount,
    ProgramStatus Status, DateTimeOffset CreatedAtUtc);
internal sealed record ProgramPage(IReadOnlyList<ProgramSummary> Items, string? NextCursor);
internal sealed record ManagementQuestion(Guid Id, int SortOrder, string Text, string[] Options, int CorrectOptionIndex, string Explanation);
internal sealed record ManagementLesson(Guid Id, int SortOrder, string Title, string Content, ManagementQuestion[] Questions);
internal sealed record ProgramView(Guid Id, string Title, string Description, string[] LearningObjectives,
    ProgramStatus Status, int Revision, string GenerationModel, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc, SourceView[] Sources, ManagementLesson[] Lessons)
{
    internal static ProgramView From(LearningProgram program) =>
        new(program.Id, program.Title, program.Description, program.LearningObjectives, program.Status,
            program.Revision, program.GenerationModel, program.CreatedAtUtc, program.UpdatedAtUtc, program.PublishedAtUtc,
            program.Sources.OrderBy(source => source.SortOrder).Select(source => new SourceView(source.DocumentId, source.FileName)).ToArray(),
            program.Lessons.OrderBy(lesson => lesson.SortOrder).Select(lesson => new ManagementLesson(lesson.Id,
                lesson.SortOrder, lesson.Title, lesson.Content, lesson.Questions.OrderBy(question => question.SortOrder)
                    .Select(question => new ManagementQuestion(question.Id, question.SortOrder, question.Text,
                        question.Options, question.CorrectOptionIndex, question.Explanation)).ToArray())).ToArray());
}

internal sealed record PublishedQuestion(Guid Id, string Text, string[] Options);
internal sealed record PublishedLesson(Guid Id, string Title, string Content, PublishedQuestion[] Questions);
internal sealed record PublishedCourse(Guid Id, string Title, string Description, string[] LearningObjectives, PublishedLesson[] Lessons);
internal sealed record PublishedAnswer(Guid QuestionId, int CorrectOptionIndex, string Explanation);
