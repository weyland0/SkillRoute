using System.Text.Json;
using System.Text.Json.Serialization;
using SkillRoute.Api.Modules.LearningDesigner;
namespace SkillRoute.Api.Modules.SalesSimulator;

internal sealed class SimulatorOptions
{
    public int MaxEmployeeMessages { get; set; } = 8;
    public int MaxSessionsPerScenario { get; set; } = 3;
    public int MaxMessageCharacters { get; set; } = 1000;
    public int MaxReplyCharacters { get; set; } = 2000;
    public int CourseContextCharacters { get; set; } = 3000;
    public int MaxContextBytes { get; set; } = 128000;
    public int MaxConcurrentRequests { get; set; } = 2;
    public int MaxEvaluationAttempts { get; set; } = 3;
    public int EvaluationRetrySeconds { get; set; } = 10;
}
internal sealed class SimulationError(int status, string code, string message) : Exception(message)
{
    internal int Status => status;
    internal string Code => code;
}
internal sealed record ScenarioInput(Guid ProgramId, string Title, string Description, string EmployeeGoal, string CustomerRole,
    string Situation, string CustomerBehavior, string[] Objections, string OpeningMessage, int Version = 0);
internal sealed record Criterion([property: JsonRequired] string Code, [property: JsonRequired] int Score,
    [property: JsonRequired] string Explanation, [property: JsonRequired] int[] EvidenceMessageNumbers);
internal sealed record EvaluationResult([property: JsonRequired] Criterion[] Criteria, [property: JsonRequired] string[] Strengths,
    [property: JsonRequired] string[] Weaknesses, [property: JsonRequired] string[] Recommendations, [property: JsonRequired] string Summary);
internal static class SimulationRules
{
    internal static readonly string[] CriterionCodes = ["NeedsDiscovery", "ProductPresentation", "ObjectionHandling", "ArgumentAccuracy", "Closing"];
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    internal static void ValidateScenario(ScenarioInput x)
    {
        if (x.ProgramId == Guid.Empty || !Text(x.Title,160) || !Text(x.Description,600) || !Text(x.EmployeeGoal,800) ||
            !Text(x.CustomerRole,400) || !Text(x.Situation,1200) || !Text(x.CustomerBehavior,800) || !Text(x.OpeningMessage,1000) ||
            x.Objections is null || x.Objections.Length is < 1 or > 5 || x.Objections.Any(o => !Text(o,300)))
            throw new SimulationError(400,"invalid_scenario","Fill all scenario fields within their limits.");
    }
    private static bool Text(string? x,int max) => !string.IsNullOrWhiteSpace(x) && x.Length <= max;
    internal static string CourseContext(PublishedCourse c,int max)
    {
        // Equal excerpt budgets preserve coverage of every lesson in the original course order.
        var sections = new[] { c.Title, c.Description, string.Join("; ",c.LearningObjectives) }
            .Concat(c.Lessons.Select(l => l.Title + "\n" + l.Content)).ToArray();
        var budget = Math.Max(1,(max - sections.Length) / sections.Length);
        return string.Join("\n",sections.Select(s => s[..Math.Min(s.Length,budget)]));
    }
    internal static string ValidateReply(string? content,int max)
    {
        if (!Text(content,max)) throw new SimulationError(502,"ai_invalid_response","The customer response is empty or too long.");
        return content!.Trim();
    }
    internal static EvaluationResult ParseEvaluation(string content,SimulationMessage[] messages)
    {
        try
        {
            var x=JsonSerializer.Deserialize<EvaluationResult>(content,Json) ?? throw InvalidEvaluation();
            if (x.Criteria is null || x.Criteria.Length != 5 || x.Criteria.Any(c => c is null) ||
                !x.Criteria.Select(c=>c.Code).Order().SequenceEqual(CriterionCodes.Order()) ||
                x.Criteria.Any(c=>c.Score is <0 or >5 || !Text(c.Explanation,1200) || c.EvidenceMessageNumbers is not {Length: >0 and <= 17} ||
                    c.EvidenceMessageNumbers.Any(n=>!messages.Any(m=>m.SequenceNumber==n))) ||
                !List(x.Strengths) || !List(x.Weaknesses) || !List(x.Recommendations) || !Text(x.Summary,1500)) throw InvalidEvaluation();
            return x;
        }
        catch(JsonException) { throw InvalidEvaluation(); }
    }
    private static bool List(string[]? x)=> x is {Length: >0 and <=8} && x.All(t=>Text(t,800));
    internal static int Total(EvaluationResult x)=>x.Criteria.Sum(c=>c.Score);
    internal static int Percent(EvaluationResult x)=>Total(x)*4;
    private static SimulationError InvalidEvaluation()=> new(502,"invalid_evaluation","The evaluation did not pass validation.");
    internal static readonly string EvaluationSchema = BuildSchema();
    private static string BuildSchema()
    {
        object text = new { type="string" };
        object texts = new { type="array",items=text };
        var criterion=new { type="object", additionalProperties=false, required=new[]{"code","score","explanation","evidenceMessageNumbers"},properties=new {
            code=new {type="string", @enum=CriterionCodes},score=new {type="integer"},explanation=text,evidenceMessageNumbers=new {type="array",items=new {type="integer"}} } };
        return JsonSerializer.Serialize(new {type="object",additionalProperties=false,required=new[]{"criteria","strengths","weaknesses","recommendations","summary"},properties=new{
            criteria=new {type="array",items=criterion},strengths=texts,weaknesses=texts,recommendations=texts,summary=text}});
    }
}
