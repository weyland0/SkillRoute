using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
namespace SkillRoute.Api.Modules.AiIntegration;

internal sealed class SpeechOptions
{
    public string Model { get; set; } = "whisper-large-v3-turbo";
    public int MaxAudioBytes { get; set; } = 10 * 1024 * 1024;
    public double MinSeconds { get; set; } = .5;
    public double MaxSeconds { get; set; } = 45;
    public int RequestsPerMinute { get; set; } = 20;
    public int ConcurrentRequests { get; set; } = 2;
}
internal sealed record Transcription(string Text, string Language = "ru");
internal sealed record AudioInput(byte[] Bytes, string ContentType, string Extension);
internal interface IAudioTranscriptionService
{
    Task<Transcription> TranscribeAsync(AudioInput audio, CancellationToken token);
}
internal sealed class FakeAudioTranscriptionService : IAudioTranscriptionService
{
    public Task<Transcription> TranscribeAsync(AudioInput audio, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new Transcription("Здравствуйте, какие задачи вам важно решить с помощью CRM?"));
    }
}
internal sealed class GroqAudioTranscriptionService(HttpClient http, IOptions<AiOptions> ai,
    IOptions<SpeechOptions> speech, TimeProvider time) : IAudioTranscriptionService
{
    public async Task<Transcription> TranscribeAsync(AudioInput audio, CancellationToken token)
    {
        var options=ai.Value;
        if(string.IsNullOrWhiteSpace(options.Groq.ApiKey)) throw new LlmFailure(503,"ai_not_configured","GroqCloud is not configured.");
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        try {
            for(var attempt=1;;attempt++) {
                using var form=new MultipartFormDataContent();
                var file=new ByteArrayContent(audio.Bytes);file.Headers.ContentType=new MediaTypeHeaderValue(audio.ContentType);
                form.Add(file,"file","recording"+audio.Extension);
                form.Add(new StringContent(speech.Value.Model),"model");form.Add(new StringContent("ru"),"language");
                form.Add(new StringContent("verbose_json"),"response_format");
                using var message=new HttpRequestMessage(HttpMethod.Post,"audio/transcriptions"){Content=form};
                message.Headers.Authorization=new AuthenticationHeaderValue("Bearer",options.Groq.ApiKey);
                HttpResponseMessage response;
                try { response=await http.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,deadline.Token); }
                catch(HttpRequestException) when(attempt<options.MaxAttempts) { await Task.Delay(TimeSpan.FromSeconds(1),deadline.Token);continue; }
                TimeSpan delay;
                using(response) {
                    if(response.IsSuccessStatusCode) return await Parse(response.Content,deadline.Token);
                    var retry=response.Headers.RetryAfter;
                    var wait=retry?.Delta ?? (retry?.Date is {} date ? date-time.GetUtcNow() : (TimeSpan?)null);
                    delay=wait is {} w && w>TimeSpan.Zero?w:TimeSpan.FromSeconds(1);
                    var status=(int)response.StatusCode;
                    if(attempt>=options.MaxAttempts || delay.TotalSeconds>options.MaxRetryDelaySeconds || (status!=429 && status is not (500 or 502 or 503 or 504)))
                        throw status switch {
                            429=>new LlmFailure(429,"ai_rate_limited","Transcription rate limit.",(int)Math.Clamp(Math.Ceiling(delay.TotalSeconds),1,86400)),
                            401 or 403=>new LlmFailure(503,"ai_provider_auth_failed","Provider credentials rejected."),
                            404=>new LlmFailure(503,"ai_model_unavailable","Speech model unavailable."),
                            400 or 413 or 415 or 422=>new LlmFailure(422,"invalid_audio","Audio rejected by speech provider."),
                            504=>new LlmFailure(504,"ai_timeout","Speech provider timed out."),
                            _ when status>=500=>new LlmFailure(503,"ai_unavailable","Speech provider unavailable."),
                            _=>new LlmFailure(502,"ai_invalid_response","Invalid speech provider response.")
                        };
                }
                await Task.Delay(delay,deadline.Token);
            }
        } catch(OperationCanceledException) when(!token.IsCancellationRequested) { throw new LlmFailure(504,"ai_timeout","Speech provider timed out."); }
        catch(HttpRequestException) { throw new LlmFailure(503,"ai_unavailable","Speech provider unavailable."); }
    }
    private async Task<Transcription> Parse(HttpContent content,CancellationToken token)
    {
        try {
            await content.LoadIntoBufferAsync(64*1024,token);
            using var json=await JsonDocument.ParseAsync(await content.ReadAsStreamAsync(token),cancellationToken:token);
            var root=json.RootElement;
            var text=root.GetProperty("text").GetString()?.Trim();
            if(string.IsNullOrWhiteSpace(text)) throw new LlmFailure(422,"empty_transcription","No intelligible speech detected.");
            if(!root.TryGetProperty("duration",out var duration) || !duration.TryGetDouble(out var seconds) || !double.IsFinite(seconds)) throw Invalid();
            if(seconds<speech.Value.MinSeconds || seconds>speech.Value.MaxSeconds+.25) throw new LlmFailure(422,"audio_duration","Audio duration is outside the configured limit.");
            if(root.TryGetProperty("segments",out var segments) && segments.ValueKind==JsonValueKind.Array && segments.GetArrayLength()>0 &&
                segments.EnumerateArray().All(s=>s.TryGetProperty("no_speech_prob",out var p) && p.TryGetDouble(out var n) && n>.9))
                throw new LlmFailure(422,"empty_transcription","No intelligible speech detected.");
            return new(text);
        } catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or HttpRequestException) { throw Invalid(); }
    }
    private static LlmFailure Invalid()=>new(502,"ai_invalid_response","Invalid speech provider response.");
}
