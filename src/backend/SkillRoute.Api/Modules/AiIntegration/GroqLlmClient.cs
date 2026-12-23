using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SkillRoute.Api.Modules.AiIntegration;

internal sealed class GroqLlmClient(HttpClient http, IOptions<AiOptions> configuration, ILogger<GroqLlmClient> logger,
    TimeProvider time) : ILlmClient
{
    private const int MaxResponseBytes = 160_000;

    public async Task<LlmCompletion> CompleteAsync(LlmRequest input, CancellationToken token)
    {
        var options = configuration.Value;
        if (string.IsNullOrWhiteSpace(options.Groq.ApiKey))
        {
            throw new LlmFailure(503, "ai_not_configured", "GroqCloud is not configured.");
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        using var schema = JsonDocument.Parse(input.Structured ? input.Schema : "{}");
        var operation = Guid.NewGuid();
        var start = Stopwatch.GetTimestamp();
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
                {
                    Content = JsonContent.Create(new
                    {
                        model = input.Model,
                        messages = input.Messages,
                        stream = false,
                        max_completion_tokens = input.MaxOutputTokens,
                        response_format = input.Structured ? (object)new
                        {
                            type = "json_schema",
                            json_schema = new { name = input.SchemaName, strict = true, schema = schema.RootElement }
                        } : new { type = "text" }
                    })
                };
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Groq.ApiKey);

                HttpResponseMessage response;
                try
                {
                    response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                }
                catch (HttpRequestException) when (attempt < options.MaxAttempts)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), limit.Token);
                    continue;
                }

                TimeSpan delay;
                using (response)
                {
                    if (response.IsSuccessStatusCode)
                    {
                        var completion = await ParseResponseAsync(response.Content, limit.Token);
                        logger.LogInformation("AI operation {Operation} model {Model} completed in {Duration} ms with {InputTokens}/{OutputTokens} tokens",
                            operation, input.Model, Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                            completion.PromptTokens, completion.CompletionTokens);
                        return completion;
                    }

                    var status = (int)response.StatusCode;
                    var retryAfter = GetRetryAfter(response.Headers.RetryAfter);
                    delay = retryAfter ?? TimeSpan.FromSeconds(1);
                    logger.LogWarning("AI operation {Operation} model {Model} attempt {Attempt} returned HTTP {Status}",
                        operation, input.Model, attempt, status);
                    if (attempt >= options.MaxAttempts || delay > TimeSpan.FromSeconds(options.MaxRetryDelaySeconds) ||
                        (response.StatusCode != HttpStatusCode.TooManyRequests && status is not (500 or 502 or 503 or 504)))
                    {
                        throw Translate(response.StatusCode, retryAfter);
                    }
                }

                await Task.Delay(delay, limit.Token);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("AI operation {Operation} model {Model} timed out", operation, input.Model);
            throw new LlmFailure(504, "ai_timeout", "The generation provider took too long to respond.");
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("AI operation {Operation} model {Model} failed to connect", operation, input.Model);
            throw new LlmFailure(503, "ai_unavailable", "The generation provider is temporarily unavailable.");
        }
    }

    private TimeSpan? GetRetryAfter(RetryConditionHeaderValue? header)
    {
        if (header?.Delta is { } delta) return delta;
        if (header?.Date is not { } date) return null;
        var interval = date - time.GetUtcNow();
        return interval > TimeSpan.Zero ? interval : TimeSpan.Zero;
    }

    private static LlmFailure Translate(HttpStatusCode status, TimeSpan? retryAfter) => status switch
    {
        HttpStatusCode.TooManyRequests => new(429, "ai_rate_limited", "The generation provider is rate limited.",
            retryAfter is { } interval ? (int)Math.Clamp(Math.Ceiling(interval.TotalSeconds), 1, 86400) : null),
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            new(503, "ai_provider_auth_failed", "The generation provider rejected its credentials."),
        HttpStatusCode.NotFound => new(503, "ai_model_unavailable", "The configured model is unavailable."),
        HttpStatusCode.GatewayTimeout => new(504, "ai_timeout", "The generation provider timed out."),
        _ when (int)status >= 500 => new(503, "ai_unavailable", "The generation provider is temporarily unavailable."),
        _ => new(502, "ai_provider_rejected", "The generation provider rejected the request.")
    };

    private static async Task<LlmCompletion> ParseResponseAsync(HttpContent content, CancellationToken token)
    {
        try
        {
            await content.LoadIntoBufferAsync(MaxResponseBytes, token);
            await using var stream = await content.ReadAsStreamAsync(token);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token);
            var root = json.RootElement;
            var choices = root.GetProperty("choices");
            if (choices.GetArrayLength() != 1) throw InvalidResponse();
            var choice = choices[0];
            var message = choice.GetProperty("message");
            var result = message.GetProperty("content").GetString();
            var finish = choice.GetProperty("finish_reason").GetString();
            if (string.IsNullOrWhiteSpace(result) || finish != "stop" ||
                message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind != JsonValueKind.Null)
            {
                throw InvalidResponse();
            }

            var usage = root.TryGetProperty("usage", out var value) ? value : default;
            return new LlmCompletion(result, finish, Tokens(usage, "prompt_tokens"), Tokens(usage, "completion_tokens"));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or
            KeyNotFoundException or FormatException or HttpRequestException)
        {
            throw InvalidResponse();
        }
    }

    private static int? Tokens(JsonElement usage, string name) =>
        usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) ? count : null;

    private static LlmFailure InvalidResponse() =>
        new(502, "ai_invalid_response", "The generation provider returned an incomplete or invalid response.");
}
