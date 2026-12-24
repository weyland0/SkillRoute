using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Options;
using SkillRoute.Api.Modules.AiIntegration;
using SkillRoute.Api.Modules.SalesSimulator;
namespace SkillRoute.UnitTests;
public sealed class AudioTranscriptionTests
{
    [Fact] public void AcceptsSupportedContainersAndChecksActualStructure() {
        Assert.Equal(".webm",RecordedAudio.Validate(AudioFixture.Webm(),"audio/webm;codecs=opus","recording.webm",new()).Extension);
        Assert.Equal(".ogg",RecordedAudio.Validate(AudioFixture.Ogg(),"audio/ogg","recording.ogg",new()).Extension);
        Assert.Equal(".mp4",RecordedAudio.Validate(AudioFixture.Mp4(),"audio/mp4","recording.m4a",new()).Extension);
        Assert.Equal("invalid_audio",Assert.Throws<SimulationError>(()=>RecordedAudio.Validate("not audio"u8.ToArray(),"audio/webm","recording.webm",new())).Code);
    }
    [Fact] public void EmptyOversizedMimeAndDurationAreEnforced() {
        Assert.Equal("empty_audio",Assert.Throws<SimulationError>(()=>RecordedAudio.Validate([],"audio/ogg","a.ogg",new())).Code);
        Assert.Equal("audio_too_large",Assert.Throws<SimulationError>(()=>RecordedAudio.Validate(new byte[11],"audio/ogg","a.ogg",new(){MaxAudioBytes=10})).Code);
        Assert.Equal("unsupported_audio",Assert.Throws<SimulationError>(()=>RecordedAudio.Validate(AudioFixture.Ogg(),"audio/mpeg","a.mp3",new())).Code);
        foreach(var duration in new[]{.1,46d})Assert.Equal("audio_duration",Assert.Throws<SimulationError>(()=>RecordedAudio.Validate(AudioFixture.Ogg(duration),"audio/ogg","a.ogg",new())).Code);
        Assert.Throws<SimulationError>(()=>RecordedAudio.Validate(AudioFixture.Ogg(),"audio/webm","a.webm",new()));
    }
    [Fact] public async Task GroqSendsAudioOnlyWithRussianLanguageAndConfiguredModel() {
        var handler=new Handler(async r=>{
            Assert.Equal("/openai/v1/audio/transcriptions",r.RequestUri!.AbsolutePath);Assert.Equal("Bearer",r.Headers.Authorization!.Scheme);
            var parts=Assert.IsType<MultipartFormDataContent>(r.Content);var fields=new Dictionary<string,string>();
            foreach(var part in parts)if(part.Headers.ContentDisposition!.Name!.Trim('"')!="file")fields[part.Headers.ContentDisposition.Name.Trim('"')]=await part.ReadAsStringAsync();
            Assert.Equal("ru",fields["language"]);Assert.Equal("configured-speech",fields["model"]);Assert.Equal("verbose_json",fields["response_format"]);Assert.DoesNotContain("prompt",fields.Keys);
            return Reply("""{"text":"Здравствуйте","duration":1} """);
        });
        var result=await Client(handler).TranscribeAsync(Audio(),default);Assert.Equal("Здравствуйте",result.Text);Assert.Equal("ru",result.Language);
    }
    [Theory]
    [InlineData("{}","ai_invalid_response")]
    [InlineData("not json","ai_invalid_response")]
    [InlineData("{\"text\":\" \"}","empty_transcription")]
    [InlineData("{\"text\":\"Привет\",\"duration\":46}","audio_duration")]
    [InlineData("{\"text\":\"Привет\",\"duration\":1,\"segments\":[{\"no_speech_prob\":0.99}]}","empty_transcription")]
    public async Task InvalidAndSilentTranscriptionsNeverBecomeMessages(string body,string code) {
        var e=await Assert.ThrowsAsync<LlmFailure>(()=>Client(new Handler(_=>Task.FromResult(Reply(body)))).TranscribeAsync(Audio(),default));Assert.Equal(code,e.Code);
    }
    [Theory][InlineData(429,"ai_rate_limited")][InlineData(503,"ai_unavailable")][InlineData(401,"ai_provider_auth_failed")][InlineData(400,"invalid_audio")]
    public async Task ProviderErrorsAreSafeAndRespectLongRetryAfter(int status,string code) {
        var handler=new Handler(_=>{var response=Reply("private provider data");response.StatusCode=(HttpStatusCode)status;response.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));return Task.FromResult(response);});
        var e=await Assert.ThrowsAsync<LlmFailure>(()=>Client(handler).TranscribeAsync(Audio(),default));Assert.Equal(code,e.Code);Assert.DoesNotContain("private",e.Message);Assert.Equal(1,handler.Calls);if(status==429)Assert.Equal(30,e.RetryAfter);
    }
    [Fact] public async Task RetriesAreBoundedAndNoKeyAvoidsNetwork() {
        var handler=new Handler(_=>{var r=Reply("");r.StatusCode=HttpStatusCode.ServiceUnavailable;return Task.FromResult(r);});await Assert.ThrowsAsync<LlmFailure>(()=>Client(handler).TranscribeAsync(Audio(),default));Assert.Equal(2,handler.Calls);
        handler=new Handler(_=>throw new Exception("network must not run"));var noKey=Client(handler,new AiOptions());Assert.Equal("ai_not_configured",(await Assert.ThrowsAsync<LlmFailure>(()=>noKey.TranscribeAsync(Audio(),default))).Code);Assert.Equal(0,handler.Calls);
    }
    [Fact] public async Task TimeoutAndCallerCancellationAreDifferent() {
        var handler=new Handler(async _=>{await Task.Delay(Timeout.Infinite,Handler.Token);return Reply("{}");});
        Assert.Equal("ai_timeout",(await Assert.ThrowsAsync<LlmFailure>(()=>Client(handler,new(){Groq=new(){ApiKey="test"},TimeoutSeconds=1}).TranscribeAsync(Audio(),default))).Code);
        using var cancel=new CancellationTokenSource();cancel.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Client(handler).TranscribeAsync(Audio(),cancel.Token));
    }
    [Fact] public async Task FakeIsExplicitAndCancellationWorksWithoutFiles() {
        var fake=new FakeAudioTranscriptionService();Assert.NotEmpty((await fake.TranscribeAsync(Audio(),default)).Text);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>fake.TranscribeAsync(Audio(),new CancellationToken(true)));
    }
    private static AudioInput Audio()=>new(AudioFixture.Ogg(),"audio/ogg",".ogg");
    private static HttpResponseMessage Reply(string body)=>new(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")};
    private static GroqAudioTranscriptionService Client(Handler handler,AiOptions? options=null)=>new(new HttpClient(handler){BaseAddress=new Uri("https://unit.test/openai/v1/")},Options.Create(options??new(){Groq=new(){ApiKey="test"}}),Options.Create(new SpeechOptions{Model="configured-speech"}),TimeProvider.System);
    private sealed class Handler(Func<HttpRequestMessage,Task<HttpResponseMessage>> send):HttpMessageHandler {
        internal int Calls;internal static CancellationToken Token;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){Calls++;Token=token;return send(request);}
    }
}
