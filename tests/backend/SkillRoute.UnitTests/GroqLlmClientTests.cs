using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkillRoute.Api.Modules.AiIntegration;

namespace SkillRoute.UnitTests;

public sealed class GroqLlmClientTests
{
    private static readonly LlmRequest Input = new("configured-model", [new("system", "A test.")],
        "course", "{\"type\":\"object\"}", 256);

    [Fact]
    public async Task SendsStrictNonStreamingCompletionAndReadsUsage()
    {
        var handler = new Stub(async (request, token) =>
        {
            Assert.Equal("/openai/v1/chat/completions", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.False(json.RootElement.GetProperty("stream").GetBoolean());
            Assert.Equal("configured-model", json.RootElement.GetProperty("model").GetString());
            Assert.True(json.RootElement.GetProperty("response_format").GetProperty("json_schema").GetProperty("strict").GetBoolean());
            Assert.False(json.RootElement.TryGetProperty("tools", out _));
            return Response(HttpStatusCode.OK, """{"choices":[{"finish_reason":"stop","message":{"content":"{}"}}],"usage":{"prompt_tokens":12,"completion_tokens":9}}""");
        });
        using var http = Http(handler);
        var output = await Client(http).CompleteAsync(Input, default);
        Assert.Equal(12, output.PromptTokens);
        Assert.Equal(9, output.CompletionTokens);
        Assert.Equal("{}", output.Content);
    }

    [Theory]
    [InlineData(401, "ai_provider_auth_failed")]
    [InlineData(403, "ai_provider_auth_failed")]
    [InlineData(404, "ai_model_unavailable")]
    [InlineData(400, "ai_provider_rejected")]
    [InlineData(429, "ai_rate_limited")]
    public async Task MapsProviderErrorsWithoutDisclosingResponseOrRetryingLongWait(int status, string code)
    {
        var handler = new Stub((_, _) =>
        {
            var response = Response((HttpStatusCode)status, "synthetic provider message");
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
            return Task.FromResult(response);
        });
        using var http = Http(handler);
        var error = await Assert.ThrowsAsync<LlmFailure>(() => Client(http).CompleteAsync(Input, default));
        Assert.Equal(code, error.Code);
        Assert.DoesNotContain("synthetic provider message", error.Message);
        Assert.Equal(1, handler.Calls);
        if (status == 429) Assert.Equal(30, error.RetryAfter);
    }

    [Fact]
    public async Task RetriesOnceOnRateLimitAndRejectsAnIncompleteResponse()
    {
        var retry = Response(HttpStatusCode.TooManyRequests, "");
        retry.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
        var handler = new Stub((_, _) => Task.FromResult(retry),
            (_, _) => Task.FromResult(Response(HttpStatusCode.OK,
                """{"choices":[{"finish_reason":"length","message":{"content":"{}"}}]}""")));
        using var http = Http(handler);
        var error = await Assert.ThrowsAsync<LlmFailure>(() => Client(http).CompleteAsync(Input, default));
        Assert.Equal("ai_invalid_response", error.Code);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task MissingKeyDoesNotSendARequest()
    {
        var handler = new Stub();
        using var http = Http(handler);
        var client = new GroqLlmClient(http, Options.Create(new AiOptions()), NullLogger<GroqLlmClient>.Instance, TimeProvider.System);
        var error = await Assert.ThrowsAsync<LlmFailure>(() => client.CompleteAsync(Input, default));
        Assert.Equal("ai_not_configured", error.Code);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task SendsPlainTextDialogueUsingConfiguredDialogueModelWithoutTools()
    {
        var handler = new Stub(async (request, token) => {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("dialogue-model", json.RootElement.GetProperty("model").GetString());
            Assert.Equal("text", json.RootElement.GetProperty("response_format").GetProperty("type").GetString());
            Assert.False(json.RootElement.TryGetProperty("tools", out _));
            return Response(HttpStatusCode.OK, """{"choices":[{"finish_reason":"stop","message":{"content":"Добрый день"}}]}""");
        });
        using var http = Http(handler);
        var result = await Client(http).CompleteAsync(Input with { Model = "dialogue-model", Structured = false, Schema = "" }, default);
        Assert.Equal("Добрый день", result.Content);
    }

    private static GroqLlmClient Client(HttpClient http) => new(http,
        Options.Create(new AiOptions { Groq = new GroqOptions { ApiKey = "synthetic-test-value" } }),
        NullLogger<GroqLlmClient>.Instance, TimeProvider.System);
    private static HttpClient Http(HttpMessageHandler handler) => new(handler)
    {
        BaseAddress = new Uri("https://example.test/openai/v1/")
    };
    private static HttpResponseMessage Response(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };
    private sealed class Stub(params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] responses)
        : HttpMessageHandler
    {
        internal int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responses[Math.Min(Calls++, responses.Length - 1)](request, cancellationToken);
    }
}
