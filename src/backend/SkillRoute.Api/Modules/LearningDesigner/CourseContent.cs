namespace SkillRoute.Api.Modules.LearningDesigner;

internal sealed record DraftContent(string? Title, string? Description, string?[]? LearningObjectives, DraftLesson?[]? Lessons);
internal sealed record DraftLesson(Guid? Id, string? Title, string? Content, DraftQuestion?[]? Questions);
internal sealed record DraftQuestion(Guid? Id, string? Text, string?[]? Options, int? CorrectOptionIndex, string? Explanation);

internal sealed record ValidCourse(string Title, string Description, string[] LearningObjectives, ValidLesson[] Lessons);
internal sealed record ValidLesson(Guid? Id, string Title, string Content, ValidQuestion[] Questions);
internal sealed record ValidQuestion(Guid? Id, string Text, string[] Options, int CorrectOptionIndex, string Explanation);

internal static class CourseValidation
{
    internal const int MaxDocuments = 3;
    internal const int MaxLessons = 4;
    internal const int MaxQuestions = 3;

    internal static ValidCourse Validate(DraftContent input)
    {
        var title = Text(input.Title, 1, 160, "title");
        var description = Text(input.Description, 12, 1500, "description");
        if (input.LearningObjectives is not { Length: >= 1 and <= 6 } || input.Lessons is not { Length: >= 1 and <= MaxLessons })
        {
            throw Invalid("Provide between one and six objectives and between one and four lessons.");
        }

        var objectives = input.LearningObjectives.Select(objective => Text(objective, 5, 250, "learning objective")).ToArray();
        Distinct(objectives, "learning objectives");
        var lessons = input.Lessons.Select(ValidateLesson).ToArray();
        if (!UniqueIds(lessons.Select(lesson => lesson.Id)) ||
            !UniqueIds(lessons.SelectMany(lesson => lesson.Questions).Select(question => question.Id)))
        {
            throw Invalid("Lesson and question identifiers must be unique.");
        }

        return new ValidCourse(title, description, objectives, lessons);
    }

    private static ValidLesson ValidateLesson(DraftLesson? lesson)
    {
        if (lesson is null || lesson.Questions is not { Length: >= 1 and <= MaxQuestions })
        {
            throw Invalid("Each lesson needs between one and three questions.");
        }

        var questions = lesson.Questions.Select(ValidateQuestion).ToArray();
        Distinct(questions.Select(question => question.Text), "questions within a lesson");
        return new ValidLesson(lesson.Id, Text(lesson.Title, 1, 160, "lesson title"),
            Text(lesson.Content, 25, 4000, "lesson content"), questions);
    }

    private static ValidQuestion ValidateQuestion(DraftQuestion? question)
    {
        if (question?.Options is not { Length: >= 2 and <= 5 } || question.CorrectOptionIndex is not { } correct ||
            correct < 0 || correct >= question.Options.Length)
        {
            throw Invalid("Each question needs two to five options and one valid correct answer.");
        }

        var options = question.Options.Select(option => Text(option, 1, 400, "answer option")).ToArray();
        Distinct(options, "answer options");
        return new ValidQuestion(question.Id, Text(question.Text, 5, 700, "question"),
            options, correct, Text(question.Explanation, 8, 1000, "answer explanation"));
    }

    private static void Distinct(IEnumerable<string> values, string field)
    {
        if (values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Count())
        {
            throw Invalid($"Duplicate {field} are not allowed.");
        }
    }

    private static bool UniqueIds(IEnumerable<Guid?> ids) =>
        ids.OfType<Guid>().All(id => id != Guid.Empty) &&
        ids.OfType<Guid>().Distinct().Count() == ids.Count(id => id.HasValue);

    private static string Text(string? value, int minimum, int maximum, string field)
    {
        var text = value?.Trim() ?? "";
        var essential = text.Count(character => char.IsLetterOrDigit(character));
        if (essential < Math.Max(1, minimum / 2) || text.Length < minimum || text.Length > maximum ||
            text.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t')))
        {
            throw Invalid($"The {field} is missing, too short, or exceeds its limit.");
        }

        return text;
    }

    private static DesignerError Invalid(string message) => new(422, "invalid_program", message);
}

internal sealed class DesignerError(int status, string code, string message) : Exception(message)
{
    internal int Status { get; } = status;
    internal string Code { get; } = code;
}
