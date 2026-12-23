namespace SkillRoute.Api.Modules.AiIntegration;

internal sealed class AiOptions
{
    public string Provider { get; set; } = "Fake";
    public GroqOptions Groq { get; set; } = new();
    public AiModels Models { get; set; } = new();
    public Guid[] AllowedOrganizations { get; set; } = [];
    public int MaxInputBytes { get; set; } = 5200;
    public int MaxOutputTokens { get; set; } = 2300;
    public int TimeoutSeconds { get; set; } = 55;
    public int MaxAttempts { get; set; } = 2;
    public int MaxRetryDelaySeconds { get; set; } = 4;
    public int MaxConcurrentGenerations { get; set; } = 2;
    public int MaxGenerationsPerMinute { get; set; } = 4;
}

internal sealed class GroqOptions
{
    public string BaseUrl { get; set; } = "https://api.groq.com/openai/v1";
    public string? ApiKey { get; set; }
}

internal sealed class AiModels
{
    public string Primary { get; set; } = "openai/gpt-oss-120b";
    public string Dialogue { get; set; } = "openai/gpt-oss-20b";
}

internal sealed record LlmMessage(string Role, string Content);
internal sealed record LlmRequest(string Model, IReadOnlyList<LlmMessage> Messages,
    string SchemaName, string Schema, int MaxOutputTokens, bool Structured = true);
internal sealed record LlmCompletion(string Content, string FinishReason, int? PromptTokens, int? CompletionTokens);

internal interface ILlmClient
{
    Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken token);
}

internal sealed class LlmFailure(int status, string code, string message, int? retryAfter = null) : Exception(message)
{
    internal int Status { get; } = status;
    internal string Code { get; } = code;
    internal int? RetryAfter { get; } = retryAfter;
}
