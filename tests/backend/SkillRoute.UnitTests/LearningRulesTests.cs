using SkillRoute.Api.Modules.LearningAndAssessment;
using SkillRoute.Api.Modules.LearningDesigner;
namespace SkillRoute.UnitTests;

public sealed class LearningRulesTests
{
    private static PublishedCourse Course() => new(Guid.NewGuid(), "Курс", "Описание", [], [
        new(Guid.NewGuid(), "Первая", "Текст", [new(Guid.NewGuid(), "Вопрос", ["А", "Б"]), new(Guid.NewGuid(), "Другой", ["А", "Б"])]),
        new(Guid.NewGuid(), "Вторая", "Текст", [new(Guid.NewGuid(), "Вопрос", ["А", "Б"])])]);
    [Theory]
    [InlineData(7, 10, true)]
    [InlineData(69, 100, false)]
    [InlineData(2, 3, false)]
    [InlineData(0, 0, false)]
    [InlineData(3, 3, true)]
    public void PassingUsesExactRatio(int correct, int total, bool expected) => Assert.Equal(expected, LearningRules.Passed(correct, total));
    [Theory]
    [InlineData(0, 4, 0)]
    [InlineData(2, 4, 50)]
    [InlineData(4, 4, 100)]
    [InlineData(0, 0, 0)]
    public void ProgressIsBasedOnPassedLessons(int passed, int total, decimal percent) => Assert.Equal(percent, LearningRules.Percent(passed, total));
    [Theory]
    [InlineData(true, 2, 2, true)]
    [InlineData(false, 2, 2, false)]
    [InlineData(true, 1, 2, false)]
    [InlineData(true, 0, 0, false)]
    public void CompletionRequiresDiagnosticAndEveryLesson(bool diagnostic, int passed, int total, bool expected) => Assert.Equal(expected, LearningRules.Completed(diagnostic, passed, total));
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(2, false, true)]
    [InlineData(3, false, false)]
    [InlineData(1, true, false)]
    public void AttemptLimit(int count, bool passed, bool expected) => Assert.Equal(expected, LearningRules.CanAttempt(count, passed));
    [Fact]
    public void DiagnosticSelectionIsStableAndCoversEveryLesson()
    {
        var c = Course(); Assert.Equal(LearningRules.Diagnostic(c), LearningRules.Diagnostic(c));
        Assert.Equal(c.Lessons.Select(l => l.Questions[0]), LearningRules.Diagnostic(c));
    }
    [Fact]
    public void RecommendationsPutWeakThemesFirstWithoutRemovingLessons()
    {
        var c = Course(); var answers = new[] { new AnswerResult(c.Lessons[0].Id, c.Lessons[0].Questions[0].Id, 0, true), new AnswerResult(c.Lessons[1].Id, c.Lessons[1].Questions[0].Id, 1, false) };
        var result = new LearningRecommendationService().Recommend(c, answers);
        Assert.Equal(c.Lessons[1].Id, result[0].LessonId); Assert.True(result[0].Priority); Assert.Equal(0, result[0].DiagnosticPercent);
        Assert.Equal(100, result[1].DiagnosticPercent); Assert.Equal(2, result.Length);
        Assert.Equal(c.Lessons.Select(l => l.Id), new LearningRecommendationService().Recommend(c, []).Select(r => r.LessonId));
    }
    [Fact]
    public void GradingCountsCorrectAnswersAndRejectsForeignMissingDuplicateAndInvalidOptions()
    {
        var c = Course(); var q = LearningRules.Diagnostic(c); var key = q.Select(x => new PublishedAnswer(x.Id, 0, "Объяснение")).ToArray();
        SubmittedAnswer[] valid = [new(q[0].Id, 0), new(q[1].Id, 1)];
        var graded = LearningRules.Grade(c, q, key, valid); Assert.Single(graded, a => a.IsCorrect);
        Assert.Equal(50, LearningRules.Percent(graded.Count(a => a.IsCorrect), graded.Length));
        foreach (var invalid in new SubmittedAnswer[][] { [], [valid[0], valid[0]], [valid[0], new(Guid.NewGuid(), 0)], [valid[0], new(q[1].Id, -1)], [valid[0], new(q[1].Id, 2)] })
            Assert.Throws<LearningError>(() => LearningRules.Grade(c, q, key, invalid));
    }
    [Fact]
    public void BestScoreKeepsTheHighestAttemptIncludingEmptyHistory()
    {
        Assert.Equal(0, LearningRules.BestScore([]));
        Assert.Equal(100, LearningRules.BestScore([(0, 3), (3, 3), (1, 3)]));
    }

}
