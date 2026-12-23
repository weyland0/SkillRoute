using SkillRoute.Api.Modules.LearningDesigner;
using System.Text.Json.Serialization;
namespace SkillRoute.Api.Modules.LearningAndAssessment;

internal sealed class LearningError(int status, string code, string message) : Exception(message)
{
    internal int Status => status;
    internal string Code => code;
}
internal sealed record SubmittedAnswer([property: JsonRequired] Guid QuestionId, [property: JsonRequired] int SelectedOptionIndex);
internal sealed record AnswerResult(Guid LessonId, Guid QuestionId, int SelectedOptionIndex, bool IsCorrect);
internal sealed record ReviewedAnswer(Guid QuestionId, int SelectedOptionIndex, bool IsCorrect, int CorrectOptionIndex, string Explanation);
internal sealed record Recommendation(Guid LessonId, string Title, int DiagnosticPercent, bool Priority, string RecommendationText);
internal interface ILearningRecommendationService
{
    Recommendation[] Recommend(PublishedCourse course, AnswerResult[] answers);
}
internal sealed class LearningRecommendationService : ILearningRecommendationService
{
    public Recommendation[] Recommend(PublishedCourse course, AnswerResult[] answers) => course.Lessons
        .Select(l => new Recommendation(l.Id, l.Title, answers.Any(a => a.LessonId == l.Id && a.IsCorrect) ? 100 : 0,
            !answers.Any(a => a.LessonId == l.Id && a.IsCorrect),
            answers.Any(a => a.LessonId == l.Id && a.IsCorrect) ? "Есть первоначальные знания. Изучите урок и пройдите тест." : "Рекомендуем изучить в первую очередь."))
        .OrderByDescending(l => l.Priority).ToArray();
}
internal static class LearningRules
{
    internal static string AssignmentStatus(bool diagnostic, DateTimeOffset? completed) => completed != null ? "completed" : diagnostic ? "inProgress" : "notStarted";
    internal const int PassPercent = 70;
    internal const int MaxAttempts = 3;
    internal static decimal Percent(int correct, int total) => total <= 0 ? 0 : decimal.Round(100m * correct / total, 2);
    internal static decimal BestScore(IEnumerable<(int Correct, int Total)> attempts) => attempts.Select(a => Percent(a.Correct, a.Total)).DefaultIfEmpty().Max();
    internal static bool Passed(int correct, int total) => total > 0 && correct * 100 >= total * PassPercent;
    internal static bool CanAttempt(int attempts, bool passed) => attempts < MaxAttempts && !passed;
    internal static bool Completed(bool diagnostic, int passed, int total) => diagnostic && total > 0 && passed == total;
    internal static PublishedQuestion[] Diagnostic(PublishedCourse course) => course.Lessons.Select(l => l.Questions[0]).ToArray();
    internal static AnswerResult[] Grade(PublishedCourse course, PublishedQuestion[] questions, PublishedAnswer[] key, SubmittedAnswer[]? answers)
    {
        if (answers is null || answers.Length != questions.Length || answers.Any(a => a is null) || answers.Select(a => a.QuestionId).Distinct().Count() != questions.Length)
            throw new LearningError(400, "invalid_answers", "Answer each question exactly once.");
        return questions.Select(q =>
        {
            var answer = answers.SingleOrDefault(a => a.QuestionId == q.Id);
            if (answer is null || answer.SelectedOptionIndex < 0 || answer.SelectedOptionIndex >= q.Options.Length)
                throw new LearningError(400, "invalid_answers", "Invalid question or option.");
            var correct = key.SingleOrDefault(k => k.QuestionId == q.Id)
                ?? throw new LearningError(409, "course_unavailable", "Published answer key is unavailable.");
            return new AnswerResult(course.Lessons.Single(l => l.Questions.Any(x => x.Id == q.Id)).Id, q.Id,
                answer.SelectedOptionIndex, answer.SelectedOptionIndex == correct.CorrectOptionIndex);
        }).ToArray();
    }
}
