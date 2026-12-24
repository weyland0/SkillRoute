using SkillRoute.Api.Modules.Reporting;
using SkillRoute.Api.Modules.SalesSimulator;
namespace SkillRoute.UnitTests;
public sealed class ReportingRulesTests
{
    [Fact] public void CriteriaKeepMissingDataNullAndUseStrictThresholdBeforeRounding(){var x=ReportRules.Criteria([new("NeedsDiscovery",2.999m,4),new("ProductPresentation",3m,4)],3);Assert.True(x[0].NeedsPractice);Assert.Equal(3m,x[0].AverageScore);Assert.False(x[1].NeedsPractice);Assert.Null(x[2].NeedsPractice);Assert.Null(x[2].AverageScore);Assert.Equal(0,x[2].SampleCount);}
    [Theory][InlineData(2,2,false)][InlineData(2,3,true)][InlineData(5,5,false)] public void ThresholdIsConfigurable(int score,int threshold,bool weak)=>Assert.Equal(weak,ReportRules.Criteria([new("NeedsDiscovery",score,1)],threshold)[0].NeedsPractice);
}
