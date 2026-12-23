using SkillRoute.Api.Modules.Reporting;
using SkillRoute.Api.Modules.LearningAndAssessment;
using SkillRoute.Api.Modules.SalesSimulator;
namespace SkillRoute.UnitTests;
public sealed class ReportingRulesTests
{
    private static LearningReportAggregate Row(int count,int completed,decimal sum,int diag,decimal diagSum,LessonReportAggregate[]? lessons=null)=>new(Guid.NewGuid(),Guid.Empty,count,count-completed,0,completed,sum,diag,diagSum,lessons??[]);
    [Fact] public void EmptyMetricsHaveCountsButNoInventedScores(){var x=ReportRules.Learning([]);Assert.Equal(0,x.AssignmentCount);Assert.Null(x.AverageProgress);Assert.Null(x.CompletionRate);Assert.Null(x.AverageDiagnosticScore);Assert.Null(x.AverageBestTestScore);}
    [Fact] public void ProgressIncludesEveryAssignmentAndDiagnosticsOnlyCompletedSamples(){var x=ReportRules.Learning([Row(3,1,100,2,100)]);Assert.Equal(33.33m,x.AverageProgress);Assert.Equal(33.33m,x.CompletionRate);Assert.Equal(50,x.AverageDiagnosticScore);Assert.Equal(2,x.DiagnosticCount);}
    [Fact] public void AggregateWeightedLessonBestsInsteadOfAllAttempts(){var p=Guid.NewGuid();var lesson=Guid.NewGuid();var x=ReportRules.Learning([Row(4,1,100,0,0,[new(p,Guid.Empty,lesson,2,1,50,1),new(p,Guid.Empty,Guid.NewGuid(),1,1,100,0)])]);Assert.Equal(66.67m,x.AverageBestTestScore);Assert.Equal(3,x.TestedLessonCount);}
    [Theory][InlineData(0,0,null)][InlineData(1,3,33.33)][InlineData(0,3,0d)][InlineData(3,3,100d)] public void CompletionAndZeroBoundary(int completed,int total,double? expected)=>Assert.Equal(expected is null?null:(decimal?)Convert.ToDecimal(expected),ReportRules.Completion(completed,total));
    [Fact] public void CriteriaKeepMissingDataNullAndUseStrictThresholdBeforeRounding(){var x=ReportRules.Criteria([new("NeedsDiscovery",2.999m,4),new("ProductPresentation",3m,4)],3);Assert.True(x[0].NeedsPractice);Assert.Equal(3m,x[0].AverageScore);Assert.False(x[1].NeedsPractice);Assert.Null(x[2].NeedsPractice);Assert.Null(x[2].AverageScore);Assert.Equal(0,x[2].SampleCount);}
    [Theory][InlineData(2,2,false)][InlineData(2,3,true)][InlineData(5,5,false)] public void ThresholdIsConfigurable(int score,int threshold,bool weak)=>Assert.Equal(weak,ReportRules.Criteria([new("NeedsDiscovery",score,1)],threshold)[0].NeedsPractice);
    [Fact] public void InvalidFiltersAndIntervalsAreRejected(){foreach(var q in new[]{new ReportQuery{Offset=-1},new(){Limit=0},new(){Limit=101},new(){Status="invalid"},new(){EvaluationStatus="pending"},new(){FromUtc=DateTimeOffset.UtcNow,ToUtc=DateTimeOffset.UtcNow.AddDays(-1)},new(){ProgramId=Guid.Empty}})Assert.Throws<ReportError>(()=>ReportingService.Validate(q));}
    [Fact] public void FilterDatesAreNormalizedToUtc(){var q=new ReportQuery{FromUtc=new DateTimeOffset(2026,1,1,3,0,0,TimeSpan.FromHours(3))};ReportingService.Validate(q);Assert.Equal(new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero),q.FromUtc);}
    [Fact] public void DifferentAssignmentsAreNotMergedIntoSingleSkillScore(){var a=ReportRules.Learning([Row(1,1,100,1,100)]);var b=ReportRules.Learning([Row(1,0,0,0,0)]);Assert.Equal(100,a.AverageProgress);Assert.Equal(0,b.AverageProgress);Assert.Null(b.AverageDiagnosticScore);}
    [Fact] public void BestAttemptUsesExistingLearningRules()=>Assert.Equal(100,LearningRules.BestScore([(0,3),(3,3),(1,3)]));
}
